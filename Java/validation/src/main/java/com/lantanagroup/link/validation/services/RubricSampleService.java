package com.lantanagroup.link.validation.services;

import com.fasterxml.jackson.core.JsonLocation;
import com.fasterxml.jackson.core.JsonProcessingException;
import com.fasterxml.jackson.databind.DeserializationFeature;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.shared.utils.LogUtils;
import com.lantanagroup.link.validation.exceptions.RubricSampleTooLargeException;
import com.lantanagroup.link.validation.exceptions.RubricSampleUnavailableException;
import com.lantanagroup.link.validation.utils.Sha256;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.core.io.ClassPathResource;
import org.springframework.core.io.Resource;
import org.springframework.stereotype.Service;

import java.io.IOException;
import java.io.InputStream;
import java.nio.ByteBuffer;
import java.nio.charset.CharacterCodingException;
import java.nio.charset.CodingErrorAction;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;

/**
 * The sample input rubric checks are tried against: a patient FHIR Bundle, kept as the JSON text it was written as.
 *
 * <p>It is read once, when the service starts, from the file {@code link.rubric.sample-path} names or, when that is
 * not set, from the bundled sample: the file on the classpath that {@code link.rubric.sample-default} names, which has
 * no default and must be set. To change the sample, replace the file and restart. A file that
 * is set but cannot be used is not left unanswered: the bundled sample is used instead, and a warning in the log says
 * which file failed and why, so the misconfiguration is not lost.
 *
 * <p>The text is kept, and is not read into objects, so a large bundle is neither copied around nor changed on its
 * way out. It is checked once, here: UTF-8, and one complete JSON value with nothing after it, which is what keeps
 * the response valid JSON. What the JSON holds is not checked: the file is trusted to be the FHIR Bundle it is meant
 * to be. When even the bundled sample fails the check the service still runs, with no sample, and {@link #get()}
 * says so.
 *
 * <p>A sample larger than {@code link.rubric.sample-max-bytes} is not sent: {@link #get()} refuses it with a message
 * that gives its size and the limit. It is not replaced by the bundled sample, as an unusable file is: it is a
 * usable sample the limit stops, and the refusal says so. Its size is taken from the file before it is read, so an
 * oversized file is never held in memory.
 */
@Service
public class RubricSampleService {

    /** The largest sample sent when {@code link.rubric.sample-max-bytes} is not set: 10 MB. */
    public static final long DEFAULT_MAX_BYTES = 10L * 1024 * 1024;

    private static final Logger logger = LoggerFactory.getLogger(RubricSampleService.class);

    /**
     * The sample as stored.
     *
     * @param json   the JSON text of the Bundle, exactly as read
     * @param sha256 the SHA-256 of {@code json} in lowercase hex, which tells a client whether its copy is current
     */
    public record Sample(String json, String sha256) {
    }

    /** One source of the sample: its size in bytes, which is known before it is read, and its bytes. */
    private interface Source {
        long size() throws IOException;

        byte[] read() throws IOException;
    }

    /**
     * What loading one source came to: the sample, or the size of a sample over the limit, or neither when the source
     * could not be used.
     */
    private record Loaded(Sample sample, long oversizedBytes) {

        static final Loaded UNUSABLE = new Loaded(null, -1);

        static Loaded of(Sample sample) {
            return new Loaded(sample, -1);
        }

        static Loaded oversized(long bytes) {
            return new Loaded(null, bytes);
        }

        boolean isOversized() {
            return oversizedBytes >= 0;
        }
    }

    private final long maxBytes;
    private final Loaded loaded;

    @Autowired
    public RubricSampleService(ObjectMapper objectMapper,
                               @Value("${link.rubric.sample-path:}") String samplePath,
                               @Value("${link.rubric.sample-max-bytes:" + DEFAULT_MAX_BYTES + "}") long maxBytes,
                               @Value("${link.rubric.sample-default}") String defaultSample) {
        this(objectMapper, samplePath, maxBytes, bundled(defaultSample));
    }

    /** The bundled sample: the file on the classpath that {@code link.rubric.sample-default} names. */
    private static Resource bundled(String defaultSample) {
        if (defaultSample == null || defaultSample.isBlank()) {
            // with no name there is no sample to fall back on; that is a mistake in the setting, not a choice
            throw new IllegalArgumentException("link.rubric.sample-default must name the bundled sample file");
        }
        return new ClassPathResource(defaultSample.strip());
    }

    // the bundled sample as a parameter so a test can make it unusable, which the real one never is
    RubricSampleService(ObjectMapper objectMapper, String samplePath, long maxBytes, Resource bundled) {
        if (maxBytes <= 0) {
            // a limit of zero or less would refuse every sample; that is a mistake in the setting, not a choice
            throw new IllegalArgumentException("link.rubric.sample-max-bytes must be greater than 0, but is "
                    + maxBytes);
        }
        this.maxBytes = maxBytes;
        this.loaded = load(objectMapper, samplePath, bundled);
    }

    /**
     * The sample, checked against the size limit before it is sent.
     *
     * @throws RubricSampleTooLargeException    when the sample is larger than {@code link.rubric.sample-max-bytes}
     * @throws RubricSampleUnavailableException when none could be loaded at startup
     */
    public Sample get() {
        if (loaded.isOversized()) {
            throw new RubricSampleTooLargeException(loaded.oversizedBytes(), maxBytes);
        }
        if (loaded.sample() == null) {
            throw new RubricSampleUnavailableException();
        }
        return loaded.sample();
    }

    private Loaded load(ObjectMapper objectMapper, String samplePath, Resource bundled) {
        if (samplePath != null && !samplePath.isBlank()) {
            Path path = Path.of(samplePath.trim());
            Loaded configured = tryLoad(objectMapper, "the configured file " + path, new Source() {
                @Override
                public long size() throws IOException {
                    return Files.size(path);
                }

                @Override
                public byte[] read() throws IOException {
                    return Files.readAllBytes(path);
                }
            }, "using the bundled sample instead");
            // a file over the limit is not replaced by the bundled sample: the refusal is what the caller sees
            if (configured != Loaded.UNUSABLE) {
                return configured;
            }
        }
        return tryLoad(objectMapper, "the bundled sample", new Source() {
            @Override
            public long size() throws IOException {
                return bundled.contentLength();
            }

            @Override
            public byte[] read() throws IOException {
                try (InputStream in = bundled.getInputStream()) {
                    return in.readAllBytes();
                }
            }
        }, "the sample endpoint will answer 503");
    }

    // The sample, its size when it is over the limit, or UNUSABLE with a warning that names the source, the reason and
    // what happens next. The sample itself is never logged. The path is the operator's own setting.
    private Loaded tryLoad(ObjectMapper objectMapper, String source, Source reader, String consequence) {
        try {
            long size = reader.size();
            if (size > maxBytes) {
                return oversized(source, size);
            }
            byte[] bytes = reader.read();
            String json = stripBom(decode(bytes));
            requireJson(objectMapper, json);
            Sample sample = new Sample(json, Sha256.hex(json));
            logger.info("Rubric sample loaded from {} ({} bytes)", LogUtils.sanitize(source), bytes.length);
            return Loaded.of(sample);
        } catch (IOException | RuntimeException e) {
            logger.warn("Rubric sample could not be loaded from {}; {}: {}", LogUtils.sanitize(source), consequence,
                    LogUtils.sanitize(e.getMessage() != null ? e.getMessage() : e.getClass().getSimpleName()));
            return Loaded.UNUSABLE;
        }
    }

    private Loaded oversized(String source, long size) {
        logger.warn("Rubric sample from {} is {} bytes, more than the limit of {} bytes "
                + "(link.rubric.sample-max-bytes); the sample endpoint will refuse to send it",
                LogUtils.sanitize(source), size, maxBytes);
        return Loaded.oversized(size);
    }

    // strict, so that text that is not UTF-8 is refused and not quietly altered
    private static String decode(byte[] bytes) throws CharacterCodingException {
        return StandardCharsets.UTF_8.newDecoder()
                .onMalformedInput(CodingErrorAction.REPORT)
                .onUnmappableCharacter(CodingErrorAction.REPORT)
                .decode(ByteBuffer.wrap(bytes))
                .toString();
    }

    // an editor on Windows may put a byte order mark in front, which is not part of the JSON
    private static String stripBom(String text) {
        return !text.isEmpty() && text.charAt(0) == '\uFEFF' ? text.substring(1) : text;
    }

    // The sample is written into the response as it is, so it must be one complete JSON value with nothing after it:
    // anything else would make every response invalid JSON. What the JSON holds is not checked.
    private static void requireJson(ObjectMapper objectMapper, String json) {
        JsonNode root;
        try {
            root = objectMapper.reader().with(DeserializationFeature.FAIL_ON_TRAILING_TOKENS).readTree(json);
        } catch (JsonProcessingException e) {
            // the parser's own message can quote the text it choked on, which is the sample's data; only where
            // it failed is reported
            JsonLocation at = e.getLocation();
            throw new IllegalArgumentException(at != null
                    ? "not valid JSON (line " + at.getLineNr() + ", column " + at.getColumnNr() + ")"
                    : "not valid JSON");
        }
        if (root == null || root.isMissingNode()) {
            throw new IllegalArgumentException("the file is empty");
        }
    }
}
