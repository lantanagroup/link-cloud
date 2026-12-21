package com.lantanagroup.link.validation.services;

import ca.uhn.fhir.context.FhirContext;
import ca.uhn.fhir.parser.StrictErrorHandler;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.exceptions.RubricSampleTooLargeException;
import com.lantanagroup.link.validation.exceptions.RubricSampleUnavailableException;
import com.lantanagroup.link.validation.utils.Sha256;
import org.hl7.fhir.r4.model.Bundle;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.extension.ExtendWith;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.io.TempDir;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.NullSource;
import org.junit.jupiter.params.provider.ValueSource;
import org.springframework.boot.test.system.CapturedOutput;
import org.springframework.boot.test.system.OutputCaptureExtension;
import org.springframework.beans.factory.config.YamlPropertiesFactoryBean;
import org.springframework.core.io.ByteArrayResource;
import org.springframework.core.io.ClassPathResource;

import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import java.util.TreeSet;
import java.util.function.Consumer;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

/**
 * {@link RubricSampleService}: where the sample comes from, that it is served exactly as stored, that any valid JSON
 * is served without its content being checked, and that anything that cannot be used is reported and replaced by the bundled sample, and when nothing can be used the service has no
 * sample instead of a wrong one.
 */
@ExtendWith(OutputCaptureExtension.class)
class RubricSampleServiceTest {

    private static final String BUNDLE = "{\"resourceType\":\"Bundle\",\"type\":\"collection\",\"entry\":["
            + "{\"resource\":{\"resourceType\":\"Observation\",\"id\":\"o1\",\"valueQuantity\":{\"value\":98.60,"
            + "\"unit\":\"°F\"}}}]}";

    private static final long MAX = RubricSampleService.DEFAULT_MAX_BYTES;

    /** The bundled sample's name, as the service's own configuration gives it. */
    static final String DEFAULT_SAMPLE = configuredDefaultSample();

    private static String configuredDefaultSample() {
        YamlPropertiesFactoryBean yaml = new YamlPropertiesFactoryBean();
        yaml.setResources(new ClassPathResource("application.yml"));
        return yaml.getObject().getProperty("link.rubric.sample-default");
    }

    private final ObjectMapper mapper = new ObjectMapper();

    @TempDir
    Path dir;

    private RubricSampleService serviceFor(String path) {
        return new RubricSampleService(mapper, path, MAX, DEFAULT_SAMPLE);
    }

    private Path write(String name, String text) throws Exception {
        return Files.writeString(dir.resolve(name), text, StandardCharsets.UTF_8);
    }

    private Path write(String name, byte[] bytes) throws Exception {
        return Files.write(dir.resolve(name), bytes);
    }

    // ------------------------------------------------------------------------------------ the bundled sample

    @ParameterizedTest(name = "[{index}] no path set ({0}) uses the bundled sample")
    @NullSource
    @ValueSource(strings = {"", "   "})
    void noPathUsesTheBundledSample(String path) {
        RubricSampleService.Sample sample = serviceFor(path).get();

        JsonNode root = readTree(sample.json());
        assertThat(root.path("resourceType").asText()).isEqualTo("Bundle");
        assertThat(root.path("entry")).isNotEmpty();
    }

    @Test
    @DisplayName("the bundled sample is served exactly as the file holds it, and its hash is the hash of that text")
    void bundledSampleIsServedAsStored() throws Exception {
        String onDisk = new String(new ClassPathResource(DEFAULT_SAMPLE).getInputStream()
                .readAllBytes(), StandardCharsets.UTF_8);

        RubricSampleService.Sample sample = serviceFor("").get();

        assertThat(sample.json()).isEqualTo(onDisk);
        assertThat(sample.sha256()).isEqualTo(Sha256.hex(onDisk)).matches("[0-9a-f]{64}");
    }

    @Test
    @DisplayName("the bundled sample is a Bundle the FHIR R4 parser accepts in strict mode, with the total it states")
    void bundledSampleIsAValidR4Bundle() {
        FhirContext fhir = FhirContext.forR4();
        fhir.setParserErrorHandler(new StrictErrorHandler());

        Bundle bundle = fhir.newJsonParser().parseResource(Bundle.class, serviceFor("").get().json());

        assertThat(bundle.getEntry()).isNotEmpty();
        assertThat(bundle.getTotal()).isEqualTo(bundle.getEntry().size());
        assertThat(bundle.getEntry()).allSatisfy(e -> assertThat(e.getFullUrl())
                .isEqualTo(e.getResource().fhirType() + "/" + e.getResource().getIdElement().getIdPart()));
    }

    @Test
    @DisplayName("every reference inside the bundled sample points at a resource in it, except the kinds it never had")
    void bundledSampleHasNoDanglingReferences() {
        JsonNode root = readTree(serviceFor("").get().json());
        Set<String> present = new HashSet<>();
        root.path("entry").forEach(e -> present.add(e.path("fullUrl").asText()));
        Set<String> missingTypes = new TreeSet<>();
        root.path("entry").forEach(e -> collectReferences(e.path("resource"), ref -> {
            if (!present.contains(ref)) {
                missingTypes.add(ref.substring(0, ref.indexOf('/')));
            }
        }));

        // the sample never held these: its Practitioners, the parents of some Locations, a payor, and a few lab
        // results a diagnostic report names. Everything else it points at is in it
        assertThat(missingTypes).isSubsetOf("Practitioner", "Location", "Organization", "Observation");
    }

    private static void collectReferences(JsonNode node, Consumer<String> sink) {
        if (node.isObject()) {
            node.fields().forEachRemaining(f -> {
                if ("reference".equals(f.getKey()) && f.getValue().isTextual()) {
                    sink.accept(f.getValue().asText());
                } else {
                    collectReferences(f.getValue(), sink);
                }
            });
        } else if (node.isArray()) {
            node.forEach(child -> collectReferences(child, sink));
        }
    }

    // ------------------------------------------------------------------------------------ the override file

    @Test
    @DisplayName("a configured file is used instead of the bundled sample, and served byte for byte")
    void overrideFileIsUsedAsStored() throws Exception {
        Path file = write("mine.json", BUNDLE);

        RubricSampleService.Sample sample = serviceFor(file.toString()).get();

        // the trailing zero of 98.60 and the degree sign survive: nothing read the text into objects and back
        assertThat(sample.json()).isEqualTo(BUNDLE).contains("98.60").contains("°F");
        assertThat(sample.sha256()).isEqualTo(Sha256.hex(BUNDLE));
    }

    @Test
    @DisplayName("a path with spaces around it is trimmed")
    void pathIsTrimmed() throws Exception {
        Path file = write("trim.json", BUNDLE);

        assertThat(serviceFor("  " + file + "  ").get().json()).isEqualTo(BUNDLE);
    }

    @Test
    @DisplayName("a byte order mark in front of the text, as some Windows editors write, is not part of the sample")
    void byteOrderMarkIsDropped() throws Exception {
        byte[] bom = {(byte) 0xEF, (byte) 0xBB, (byte) 0xBF};
        byte[] body = BUNDLE.getBytes(StandardCharsets.UTF_8);
        byte[] both = new byte[bom.length + body.length];
        System.arraycopy(bom, 0, both, 0, bom.length);
        System.arraycopy(body, 0, both, bom.length, body.length);
        Path file = write("bom.json", both);

        assertThat(serviceFor(file.toString()).get().json()).isEqualTo(BUNDLE);
    }

    @Test
    @DisplayName("the same hash for the same text, a different one when a single character differs")
    void hashFollowsTheText() throws Exception {
        String a = serviceFor(write("a.json", BUNDLE).toString()).get().sha256();
        String again = serviceFor(write("b.json", BUNDLE).toString()).get().sha256();
        String other = serviceFor(write("c.json", BUNDLE.replace("98.60", "98.61")).toString()).get().sha256();

        assertThat(again).isEqualTo(a);
        assertThat(other).isNotEqualTo(a);
    }

    @Test
    @DisplayName("the sample is read once, when the service starts: a later change to the file waits for a restart")
    void readOnceAtStartup() throws Exception {
        Path file = write("once.json", BUNDLE);
        RubricSampleService service = serviceFor(file.toString());
        RubricSampleService.Sample first = service.get();

        Files.writeString(file, BUNDLE.replace("o1", "changed"), StandardCharsets.UTF_8);

        assertThat(service.get()).isSameAs(first);
        assertThat(service.get().json()).contains("\"o1\"").doesNotContain("changed");
        assertThat(serviceFor(file.toString()).get().json()).contains("changed");
    }

    // ------------------------------------------------------------------------------------ what cannot be used

    private String bundledJson() {
        return serviceFor("").get().json();
    }

    // a configured file that cannot be used leaves the bundled sample in its place, never a broken or an empty one
    private void assertFallsBackToBundled(RubricSampleService service) {
        assertThat(service.get().json()).isEqualTo(bundledJson());
        assertThat(service.get().sha256()).isEqualTo(Sha256.hex(bundledJson()));
    }

    private void assertUnavailable(RubricSampleService service) {
        assertThatThrownBy(service::get)
                .isInstanceOf(RubricSampleUnavailableException.class)
                .hasMessage("Sample is unavailable");
    }

    @Test
    @DisplayName("a file that is not there: the bundled sample is used")
    void missingFile() {
        assertFallsBackToBundled(serviceFor(dir.resolve("nope.json").toString()));
    }

    @Test
    @DisplayName("a folder where a file was meant")
    void folder() {
        assertFallsBackToBundled(serviceFor(dir.toString()));
    }

    @Test
    @DisplayName("an empty file")
    void emptyFile() throws Exception {
        assertFallsBackToBundled(serviceFor(write("empty.json", "").toString()));
        assertFallsBackToBundled(serviceFor(write("blank.json", "  \n ").toString()));
    }

    // the sample is written into every response as it is, so only one complete JSON value with nothing after it
    // keeps those responses valid JSON
    @ParameterizedTest(name = "[{index}] not one complete JSON value, so the bundled sample is used: {0}")
    @ValueSource(strings = {
            "not json at all",
            "{\"resourceType\":\"Bundle\"",
            "{\"resourceType\":\"Bundle\",}",
            "{'resourceType':'Bundle'}",
            "{\"resourceType\":\"Bundle\"} {\"resourceType\":\"Bundle\"}",
            "{\"resourceType\":\"Bundle\"} trailing text",
            "{\"resourceType\":\"Bundle\"}]",
            "[1, 2"
    })
    void notJson(String text) throws Exception {
        assertFallsBackToBundled(serviceFor(write("bad.json", text).toString()));
    }

    // what the JSON holds is not checked: a file that is valid JSON is served as it is, whatever it is
    @ParameterizedTest(name = "[{index}] valid JSON, served as it is: {0}")
    @ValueSource(strings = {
            "{\"resourceType\":\"Patient\",\"id\":\"p1\"}",
            "{\"resourceType\":\"bundle\"}",
            "{\"type\":\"collection\"}",
            "{}",
            "[]",
            "\"Bundle\"",
            "42",
            "null",
            "  {\"resourceType\":\"Bundle\"}\n\n"
    })
    void anyJsonIsServed(String text) throws Exception {
        RubricSampleService.Sample sample = serviceFor(write("any.json", text).toString()).get();

        assertThat(sample.json()).isEqualTo(text);
        assertThat(sample.sha256()).isEqualTo(Sha256.hex(text));
    }

    @Test
    @DisplayName("text that is not UTF-8 is refused, not quietly changed")
    void notUtf8() throws Exception {
        byte[] bytes = ("{\"resourceType\":\"Bundle\",\"note\":\"").getBytes(StandardCharsets.UTF_8);
        byte[] tail = {(byte) 0xC3, (byte) 0x28, '"', '}'};
        byte[] all = new byte[bytes.length + tail.length];
        System.arraycopy(bytes, 0, all, 0, bytes.length);
        System.arraycopy(tail, 0, all, bytes.length, tail.length);

        assertFallsBackToBundled(serviceFor(write("latin.json", all).toString()));
    }

    @Test
    @DisplayName("a usable file is used even when the bundled sample would not be")
    void usableFileDoesNotNeedTheBundledSample() throws Exception {
        Path file = write("fine.json", BUNDLE);

        RubricSampleService service = new RubricSampleService(mapper, file.toString(), MAX,
                new ByteArrayResource("not a bundle".getBytes(StandardCharsets.UTF_8)));

        assertThat(service.get().json()).isEqualTo(BUNDLE);
    }

    // ------------------------------------------------------------------------------------ what is logged

    // the log lines this service wrote
    private static List<String> sampleLog(CapturedOutput output) {
        return output.getAll().lines().filter(l -> l.contains("RubricSampleService")).toList();
    }

    @Test
    @DisplayName("a file that cannot be used is reported as one warning naming the file and the reason, and the bundled sample is used")
    void warnsWhenFallingBack(CapturedOutput output) {
        serviceFor(dir.resolve("gone.json").toString());

        assertThat(sampleLog(output)).filteredOn(l -> l.contains("WARN")).singleElement().satisfies(line ->
                assertThat(line).contains("the configured file").contains("gone.json")
                        .contains("using the bundled sample instead"));
    }

    @Test
    @DisplayName("nothing is warned about when the sample loads as configured, or when the bundled one is used by default")
    void quietWhenAllIsWell(CapturedOutput output) throws Exception {
        serviceFor(write("ok.json", BUNDLE).toString());
        serviceFor("");

        assertThat(sampleLog(output)).noneMatch(l -> l.contains("WARN") || l.contains("ERROR"));
    }

    @Test
    @DisplayName("the text of a sample that cannot be used is not copied into the log")
    void neverLogsTheText(CapturedOutput output) throws Exception {
        // not valid JSON, at a word the parser would otherwise quote in its message
        serviceFor(write("secret.json", "{\"name\": Confidential Person, \"ssn\": 999-01-2345}").toString());

        assertThat(output.getAll()).doesNotContain("Confidential").doesNotContain("Person").doesNotContain("999-01");
        assertThat(sampleLog(output)).filteredOn(l -> l.contains("WARN")).singleElement().satisfies(line ->
                assertThat(line).contains("not valid JSON (line 1, column"));
    }

    // ------------------------------------------------------------------------------------ nothing usable at all

    @Test
    @DisplayName("when the bundled sample cannot be used either, the service still starts and the sample is unavailable")
    void nothingUsable() {
        assertUnavailable(new RubricSampleService(mapper, "", MAX,
                new ByteArrayResource("not a bundle".getBytes(StandardCharsets.UTF_8))));
        assertUnavailable(new RubricSampleService(mapper, "", MAX,
                new ByteArrayResource("{\"resourceType\":\"Bundle\"".getBytes(StandardCharsets.UTF_8))));
        assertUnavailable(new RubricSampleService(mapper, "", MAX, new ClassPathResource("no-such-sample.json")));
    }

    @Test
    @DisplayName("a configured file that cannot be used, with a bundled sample that cannot be either, is unavailable")
    void neitherUsable() {
        assertUnavailable(new RubricSampleService(mapper, dir.resolve("gone.json").toString(), MAX,
                new ByteArrayResource(new byte[0])));
    }

    // ------------------------------------------------------------------------------------ the size limit

    private static final int BUNDLE_BYTES = BUNDLE.getBytes(StandardCharsets.UTF_8).length;

    private void assertTooLarge(RubricSampleService service, long size, long limit) {
        assertThatThrownBy(service::get)
                .isInstanceOf(RubricSampleTooLargeException.class)
                .isInstanceOf(RubricSampleUnavailableException.class)
                .hasMessage("Sample is too large to send: it is " + size + " bytes and the limit is " + limit + " bytes")
                .satisfies(e -> {
                    assertThat(((RubricSampleTooLargeException) e).getSizeBytes()).isEqualTo(size);
                    assertThat(((RubricSampleTooLargeException) e).getMaxBytes()).isEqualTo(limit);
                });
    }

    @Test
    @DisplayName("the limit is 10 MB unless it is set")
    void defaultLimitIsTenMegabytes() {
        assertThat(RubricSampleService.DEFAULT_MAX_BYTES).isEqualTo(10_485_760L);
    }

    @Test
    @DisplayName("the bundled sample is well within the default limit")
    void bundledSampleIsWithinTheLimit() throws Exception {
        assertThat(new ClassPathResource(DEFAULT_SAMPLE).contentLength()).isLessThan(MAX);
        assertThat(serviceFor("").get()).isNotNull();
    }

    @Test
    @DisplayName("a sample exactly at the limit is sent")
    void exactlyAtTheLimitIsSent() throws Exception {
        Path file = write("exact.json", BUNDLE);

        assertThat(new RubricSampleService(mapper, file.toString(), BUNDLE_BYTES, DEFAULT_SAMPLE).get().json()).isEqualTo(BUNDLE);
    }

    @Test
    @DisplayName("a configured sample one byte over the limit is refused with its size and the limit, not swapped for the bundled one")
    void configuredOverTheLimitIsRefused() throws Exception {
        Path file = write("big.json", BUNDLE);

        assertTooLarge(new RubricSampleService(mapper, file.toString(), BUNDLE_BYTES - 1, DEFAULT_SAMPLE), BUNDLE_BYTES, BUNDLE_BYTES - 1);
    }

    @Test
    @DisplayName("the size counts bytes, not characters: the degree sign is two bytes")
    void sizeIsInBytes() throws Exception {
        Path file = write("bytes.json", BUNDLE);

        // one character fewer than the bytes, so a count of characters would have let it through
        assertThat(BUNDLE.length()).isEqualTo(BUNDLE_BYTES - 1);
        assertTooLarge(new RubricSampleService(mapper, file.toString(), BUNDLE.length(), DEFAULT_SAMPLE), BUNDLE_BYTES, BUNDLE.length());
    }

    @Test
    @DisplayName("a byte order mark counts towards the size, since it is in the file")
    void byteOrderMarkCounts() throws Exception {
        byte[] bom = {(byte) 0xEF, (byte) 0xBB, (byte) 0xBF};
        byte[] body = BUNDLE.getBytes(StandardCharsets.UTF_8);
        byte[] both = new byte[bom.length + body.length];
        System.arraycopy(bom, 0, both, 0, bom.length);
        System.arraycopy(body, 0, both, bom.length, body.length);
        Path file = write("bom-big.json", both);

        assertTooLarge(new RubricSampleService(mapper, file.toString(), BUNDLE_BYTES, DEFAULT_SAMPLE), both.length, BUNDLE_BYTES);
    }

    @Test
    @DisplayName("a file over the default 10 MB limit is refused by its size alone, before it is read or checked")
    void overTheDefaultLimit() throws Exception {
        // not JSON at all: had it been read, it would have been unusable and the bundled sample used instead
        Path file = write("huge.json", new byte[(int) MAX + 1]);

        assertTooLarge(serviceFor(file.toString()), MAX + 1, MAX);
    }

    @Test
    @DisplayName("a bundled sample over the limit is refused the same way")
    void bundledOverTheLimitIsRefused() {
        assertTooLarge(new RubricSampleService(mapper, "", BUNDLE_BYTES - 1,
                new ByteArrayResource(BUNDLE.getBytes(StandardCharsets.UTF_8))), BUNDLE_BYTES, BUNDLE_BYTES - 1);
    }

    @Test
    @DisplayName("a configured file that cannot be used falls back to the bundled sample, which is then held to the limit too")
    void fallbackIsHeldToTheLimit() {
        assertTooLarge(new RubricSampleService(mapper, dir.resolve("gone.json").toString(), BUNDLE_BYTES - 1,
                new ByteArrayResource(BUNDLE.getBytes(StandardCharsets.UTF_8))), BUNDLE_BYTES, BUNDLE_BYTES - 1);
    }

    @Test
    @DisplayName("a sample over the limit is reported as one warning naming the source, its size and the limit")
    void warnsWhenTooLarge(CapturedOutput output) throws Exception {
        Path file = write("big-log.json", BUNDLE);

        new RubricSampleService(mapper, file.toString(), 10, DEFAULT_SAMPLE);

        assertThat(sampleLog(output)).filteredOn(l -> l.contains("WARN")).singleElement().satisfies(line ->
                assertThat(line).contains("big-log.json").contains(BUNDLE_BYTES + " bytes")
                        .contains("limit of 10 bytes").contains("link.rubric.sample-max-bytes"));
        assertThat(output.getAll()).doesNotContain("98.60");
    }

    @ParameterizedTest(name = "[{index}] a limit of {0} is refused when the service starts")
    @ValueSource(longs = {0, -1, Long.MIN_VALUE})
    void limitMustBePositive(long limit) {
        assertThatThrownBy(() -> new RubricSampleService(mapper, "", limit, DEFAULT_SAMPLE))
                .isInstanceOf(IllegalArgumentException.class)
                .hasMessage("link.rubric.sample-max-bytes must be greater than 0, but is " + limit);
    }

    @Test
    @DisplayName("the configuration names a bundled sample that is on the classpath")
    void configuredDefaultSampleExists() {
        assertThat(DEFAULT_SAMPLE).isNotBlank();
        assertThat(new ClassPathResource(DEFAULT_SAMPLE).exists()).isTrue();
    }

    @Test
    @DisplayName("the bundled sample is the file the configuration names, not a fixed one")
    void defaultSampleComesFromConfiguration() {
        RubricSampleService service = new RubricSampleService(mapper, "", MAX, "missing-default-sample.json");

        assertUnavailable(service);
    }

    @ParameterizedTest(name = "[{index}] a bundled sample name of \"{0}\" is refused when the service starts")
    @NullSource
    @ValueSource(strings = {"", "   "})
    void defaultSampleMustBeNamed(String name) {
        assertThatThrownBy(() -> new RubricSampleService(mapper, "", MAX, name))
                .isInstanceOf(IllegalArgumentException.class)
                .hasMessage("link.rubric.sample-default must name the bundled sample file");
    }

    private JsonNode readTree(String json) {
        try {
            return mapper.readTree(json);
        } catch (Exception e) {
            throw new AssertionError(e);
        }
    }
}
