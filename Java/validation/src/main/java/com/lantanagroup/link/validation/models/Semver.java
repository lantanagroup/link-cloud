package com.lantanagroup.link.validation.models;

import com.lantanagroup.link.validation.entities.RubricVersion;

import java.util.Comparator;
import java.util.Optional;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

// Semantic ordering in Java — the DB stores semver as a string, and lexically 1.10.0 < 1.9.0.
// Kept intentionally simple: MAJOR.MINOR.PATCH only, no pre-release tags.
public record Semver(long major, long minor, long patch) implements Comparable<Semver> {

    public static final Pattern PATTERN = Pattern.compile("^(\\d+)\\.(\\d+)\\.(\\d+)$");

    public static Semver parse(String value) {
        if (value == null) {
            throw new IllegalArgumentException("semver is null");
        }
        Matcher m = PATTERN.matcher(value.trim());
        if (!m.matches()) {
            throw new IllegalArgumentException(
                    "'" + value + "' is not a valid semantic version (expected MAJOR.MINOR.PATCH, e.g. 1.2.0)");
        }
        try {
            // long, not int — timestamp-style components like 1.0.1753017600000 must not overflow
            return new Semver(
                    Long.parseLong(m.group(1)),
                    Long.parseLong(m.group(2)),
                    Long.parseLong(m.group(3)));
        } catch (NumberFormatException e) {
            throw new IllegalArgumentException(
                    "'" + value + "' has a numeric component out of range: each of MAJOR, MINOR, PATCH must be "
                            + "less than " + Long.MAX_VALUE, e);
        }
    }

    public static boolean isValid(String value) {
        if (value == null) {
            return false;
        }
        try {
            parse(value);
            return true;
        } catch (IllegalArgumentException e) {
            return false;
        }
    }

    // pre-validation rows may hold unparseable values; sort those lowest instead of throwing
    public static Comparator<RubricVersion> versionComparator() {
        return Comparator.comparing(RubricVersion::getSemver, valueComparator());
    }

    // the same order for semvers held as text
    public static Comparator<String> valueComparator() {
        return Comparator.comparing(Semver::safeParse, Comparator.nullsFirst(Comparator.naturalOrder()));
    }

    private static Semver safeParse(String value) {
        return tryParse(value).orElse(null);
    }

    // the version, or empty when the value is null or not a version, for callers that skip such values
    public static Optional<Semver> tryParse(String value) {
        try {
            return value != null ? Optional.of(parse(value)) : Optional.empty();
        } catch (IllegalArgumentException e) {
            return Optional.empty();
        }
    }

    // canonical form with leading zeros stripped, e.g. "01.02.3" -> "1.2.3" — used so
    // storage/lookup treat numerically-equal segments as the same version
    public String toCanonicalString() {
        return major + "." + minor + "." + patch;
    }

    // true once leading zeros are stripped, e.g. "0.00.0" -> "0.0.0" — reserved, never a
    // registrable version
    public boolean isZero() {
        return major == 0 && minor == 0 && patch == 0;
    }

    // canonical form if the value parses, otherwise the value unchanged. This is the single
    // normalization entry point every semver-keyed storage/lookup goes through, so "01.2.3" and
    // "1.2.3" resolve to one row; an unparseable value is passed through so it still 404s/400s
    // exactly as it did before normalization instead of failing here.
    public static String normalize(String value) {
        try {
            return parse(value).toCanonicalString();
        } catch (IllegalArgumentException e) {
            return value;
        }
    }

    @Override
    public int compareTo(Semver o) {
        int c = Long.compare(major, o.major);
        if (c != 0) return c;
        c = Long.compare(minor, o.minor);
        if (c != 0) return c;
        return Long.compare(patch, o.patch);
    }
}
