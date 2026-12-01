package com.lantanagroup.link.shared.audit;

import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.util.PatternMatchUtils;

import java.util.ArrayList;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.TreeSet;

/**
 * Which properties are masked in an audit event, and which are bookkeeping timestamps to skip. Starts from
 * the shared lists and can only grow, through {@link AuditMaskingCustomizer}s.
 * <p>
 * A masked name is the same name however it is written: case does not count, and neither do separators, so
 * {@code ConnectionString} masks {@code connection_string} and {@code connection-string} too. A value is
 * often stored under such a form of its property's name (a JSON column written in snake case), and what is
 * masked under one must be masked under the other.
 */
public final class AuditMasking {
    public static final String REDACTED = "[redacted]";

    private static final Logger logger = LoggerFactory.getLogger(AuditMasking.class);

    private static final List<String> SHARED_NAMES = List.of(
            "Password", "Secret", "ClientSecret", "Token", "AccessToken", "RefreshToken", "ApiKey",
            "PrivateKey", "Passphrase", "ConnectionString", "Authentication", "Credentials");
    private static final List<String> SHARED_PATTERNS = List.of("*Secret*", "*Password*", "*Token*", "*Key");
    private static final List<String> SHARED_TIMESTAMP_NAMES = List.of(
            "ModifyDate", "ModifiedDate", "ModifiedOn", "LastModifiedOn", "UpdatedAt", "LastUpdatedDate",
            "LastUpdated");

    private final Set<String> names = new TreeSet<>(String.CASE_INSENSITIVE_ORDER);
    private final List<String> patterns = new ArrayList<>();
    // The names and patterns again, lower-cased and with their separators left out, kept in step with them.
    private final Set<String> plainNames = new HashSet<>();
    private final List<String> plainPatterns = new ArrayList<>();
    private final Set<String> timestampNames = new TreeSet<>(String.CASE_INSENSITIVE_ORDER);

    public AuditMasking(List<AuditMaskingCustomizer> customizers) {
        timestampNames.addAll(SHARED_TIMESTAMP_NAMES);

        Additions additions = new Additions(names, patterns, timestampNames, plainNames, plainPatterns);
        SHARED_NAMES.forEach(additions::addName);
        SHARED_PATTERNS.forEach(additions::addPattern);
        if (customizers != null) {
            for (AuditMaskingCustomizer customizer : customizers) {
                if (customizer != null) {
                    customizer.customize(additions);
                }
            }
        }

        logger.info("Audit masking: names={}, patterns={}, timestampNames={}", names, patterns, timestampNames);
    }

    /**
     * True when the name is in the masked-name list or matches a masked pattern, without regard to case or
     * to separators: {@code connection_string} is {@code ConnectionString}.
     */
    public boolean isMasked(String propertyName) {
        if (propertyName == null || propertyName.isEmpty()) {
            return false;
        }
        if (names.contains(propertyName)) {
            return true;
        }
        String lowerName = propertyName.toLowerCase(Locale.ROOT);
        for (String pattern : patterns) {
            if (PatternMatchUtils.simpleMatch(pattern.toLowerCase(Locale.ROOT), lowerName)) {
                return true;
            }
        }
        String plainName = AuditJson.pathName(propertyName);
        if (plainName.isEmpty()) {
            return false;
        }
        if (plainNames.contains(plainName)) {
            return true;
        }
        for (String pattern : plainPatterns) {
            if (PatternMatchUtils.simpleMatch(pattern, plainName)) {
                return true;
            }
        }
        return false;
    }

    /**
     * A pattern with the separators left out of its text, its {@code *} kept; null when nothing but
     * {@code *} would be left, which would match every name.
     */
    private static String plainPattern(String pattern) {
        StringBuilder plain = new StringBuilder();
        boolean text = false;
        String[] parts = pattern.split("\\*", -1);
        for (int i = 0; i < parts.length; i++) {
            if (i > 0) {
                plain.append('*');
            }
            String name = AuditJson.pathName(parts[i]);
            text |= !name.isEmpty();
            plain.append(name);
        }
        return text ? plain.toString() : null;
    }

    /** True when the name is a bookkeeping timestamp that is never reported, without regard to case. */
    public boolean isTimestamp(String propertyName) {
        return propertyName != null && timestampNames.contains(propertyName);
    }

    public Set<String> names() {
        return Collections.unmodifiableSet(names);
    }

    public List<String> patterns() {
        return Collections.unmodifiableList(patterns);
    }

    public Set<String> timestampNames() {
        return Collections.unmodifiableSet(timestampNames);
    }

    /** Add-only view of the rules handed to customizers. Blank arguments are ignored. */
    public static final class Additions {
        private final Set<String> names;
        private final List<String> patterns;
        private final Set<String> timestampNames;
        private final Set<String> plainNames;
        private final List<String> plainPatterns;

        private Additions(Set<String> names, List<String> patterns, Set<String> timestampNames,
                          Set<String> plainNames, List<String> plainPatterns) {
            this.names = names;
            this.patterns = patterns;
            this.timestampNames = timestampNames;
            this.plainNames = plainNames;
            this.plainPatterns = plainPatterns;
        }

        public Additions addName(String name) {
            if (!isBlank(name)) {
                names.add(name.trim());
                String plain = AuditJson.pathName(name);
                if (!plain.isEmpty()) {
                    plainNames.add(plain);
                }
            }
            return this;
        }

        public Additions addPattern(String pattern) {
            if (!isBlank(pattern)) {
                patterns.add(pattern.trim());
                String plain = plainPattern(pattern.trim());
                if (plain != null) {
                    plainPatterns.add(plain);
                }
            }
            return this;
        }

        public Additions addTimestampName(String name) {
            if (!isBlank(name)) {
                timestampNames.add(name.trim());
            }
            return this;
        }
    }

    private static boolean isBlank(String value) {
        return value == null || value.isBlank();
    }
}
