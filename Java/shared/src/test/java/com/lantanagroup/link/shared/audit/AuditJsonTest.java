package com.lantanagroup.link.shared.audit;

import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import org.junit.jupiter.api.Assertions;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.ValueSource;

import java.time.Instant;
import java.util.ArrayList;
import java.util.EnumMap;
import java.util.List;
import java.util.Map;
import java.util.Set;

public class AuditJsonTest {
    private static final List<String> WIRE_NAMES = List.of(
            "FacilityId", "ServiceName", "CorrelationId", "EventDate", "UserId", "User", "Action",
            "Resource", "ResourceId", "PatientId", "PropertyChanges", "Notes");

    @Test
    public void wireMapper_writesEveryNull() {
        JsonNode tree = AuditJson.wireMapper().valueToTree(minimalEvent(Instant.parse("2026-11-23T15:04:05.123Z")));

        Assertions.assertEquals(WIRE_NAMES, fieldNames(tree));
        for (String name : WIRE_NAMES) {
            if (!name.equals("Action") && !name.equals("EventDate")) {
                Assertions.assertTrue(tree.get(name).isNull(), name + " should be written as null");
            }
        }
    }

    @ParameterizedTest
    @ValueSource(strings = {"2026-11-23T15:04:05.123Z", "2026-11-23T15:04:05.120Z", "2026-11-23T15:04:05.000Z"})
    public void wireMapper_eventDate_isUtcTextEndingInZ(String instant) {
        Instant eventDate = Instant.parse(instant);

        JsonNode value = AuditJson.wireMapper().valueToTree(minimalEvent(eventDate)).get("EventDate");

        Assertions.assertTrue(value.isTextual(), "EventDate should be text, was " + value.getNodeType());
        Assertions.assertTrue(value.asText().endsWith("Z"), value.asText());
        Assertions.assertEquals(eventDate, Instant.parse(value.asText()));
    }

    // The exact texts AuditEventMessageContractTests.Consume_JavaEventDate_ReadsTrailingZeroAndWholeSecondForms
    // reads on the .NET side; Java must write each of them as given.
    @ParameterizedTest
    @ValueSource(strings = {"2026-11-23T15:04:05.120Z", "2026-11-23T15:04:05.100Z", "2026-11-23T15:04:05Z"})
    public void wireMapper_eventDate_isTheTextDotNetReads(String literal) {
        JsonNode value = AuditJson.wireMapper().valueToTree(minimalEvent(Instant.parse(literal))).get("EventDate");

        Assertions.assertEquals(literal, value.asText());
    }

    @Test
    public void wireMapper_action_usesDotNetMemberNames() {
        Map<AuditAction, String> expected = new EnumMap<>(AuditAction.class);
        expected.put(AuditAction.CREATE, "Create");
        expected.put(AuditAction.UPDATE, "Update");
        expected.put(AuditAction.DELETE, "Delete");
        expected.put(AuditAction.QUERY, "Query");
        expected.put(AuditAction.SUBMIT, "Submit");
        expected.put(AuditAction.RESTORE, "Restore");
        expected.put(AuditAction.SOFT_DELETE, "SoftDelete");
        Assertions.assertEquals(AuditAction.values().length, expected.size());

        ObjectMapper mapper = AuditJson.wireMapper();
        for (Map.Entry<AuditAction, String> entry : expected.entrySet()) {
            AuditEventMessage event = new AuditEventMessage(null, null, null, null, null, null, entry.getKey(),
                    null, null, null, null, null);
            Assertions.assertEquals(entry.getValue(), mapper.valueToTree(event).get("Action").asText());
        }
    }

    @Test
    public void wireMapper_isUnaffectedByHostNamingStrategy() {
        ObjectMapper mapper = AuditJson.wireMapper();

        Assertions.assertNull(mapper.getPropertyNamingStrategy());
        JsonNode tree = mapper.valueToTree(new AuditEventMessage(null, null, null, null, null, null, AuditAction.UPDATE,
                null, null, null, List.of(new PropertyChange("Title", "Old", "New")), null));
        Assertions.assertEquals(WIRE_NAMES, fieldNames(tree));
        Assertions.assertEquals(List.of("PropertyName", "InitialPropertyValue", "NewPropertyValue", "Entity", "RowKey"),
                fieldNames(tree.get("PropertyChanges").get(0)));
    }

    @Test
    public void logLine_isOneLineAndEscapesNonAscii() {
        AuditEventMessage event = new AuditEventMessage(null, null, null, null, null, null, AuditAction.UPDATE,
                null, null, null, null, "a\nbé");

        String line = AuditJson.logLine(event);

        Assertions.assertFalse(line.contains("\n"), line);
        Assertions.assertFalse(line.contains("\r"), line);
        Assertions.assertFalse(line.contains("é"), line);
        Assertions.assertTrue(line.contains("\\u00e9") || line.contains("\\u00E9"), line);
        Assertions.assertTrue(line.contains("a\\nb"), line);
    }

    /** The line that stands in for the JSON keeps the event's text and lets no control character through. */
    @Test
    public void unwritten_keepsTheTextAndEscapesEveryControlCharacter() {
        Object event = new Object() {
            @Override
            public String toString() {
                return "note=a\nb\u0007c\u00e9";
            }
        };

        String line = AuditJson.unwritten(event);

        Assertions.assertEquals("note=a\\nb\\u0007c\\u00E9".toLowerCase(), line.toLowerCase());
        Assertions.assertTrue(line.chars().allMatch(c -> c >= 0x20 && c < 0x7f), line);
    }

    @Test
    public void unwritten_ofAnEventWhoseTextCannotBeHad_isAFixedLine() {
        Object event = new Object() {
            @Override
            public String toString() {
                throw new IllegalStateException("no text");
            }
        };

        Assertions.assertEquals("(the audit event could not be written to the log)", AuditJson.unwritten(event));
    }

    private static AuditEventMessage minimalEvent(Instant eventDate) {
        return new AuditEventMessage(null, null, null, eventDate, null, null, AuditAction.UPDATE,
                null, null, null, null, null);
    }

    private static List<String> fieldNames(JsonNode node) {
        List<String> names = new ArrayList<>();
        node.fieldNames().forEachRemaining(names::add);
        return names;
    }

    @Test
    public void differingPaths_namesEachFieldThatDiffers_lowerCased() {
        Assertions.assertEquals(Set.of("/seen", "/inner/endhour"), AuditJson.differingPaths(
                "{\"Seen\":\"a\",\"same\":1,\"inner\":{\"startHour\":1,\"endHour\":5}}",
                "{\"Seen\":\"b\",\"same\":1,\"inner\":{\"startHour\":1,\"endHour\":7}}"));
    }

    /** A naming strategy may store a property under another spelling of its name. */
    @Test
    public void differingPaths_ignoresCaseAndSeparatorsInAName() {
        Assertions.assertEquals(Set.of("/starthour"),
                AuditJson.differingPaths("{\"start_hour\":1}", "{\"start_hour\":2}"));
        Assertions.assertEquals("starthour", AuditJson.pathName("startHour"));
    }

    /**
     * Two stored names that read as one path cannot be told apart, so a difference under either is one that
     * cannot be accounted for; while nothing under them differs, they do not matter.
     */
    @Test
    public void differingPaths_twoNamesReadingAsOnePath_cannotBeToldWhenEitherDiffers() {
        Assertions.assertNull(AuditJson.differingPaths(
                "{\"label\":\"a\",\"label_\":\"x\"}", "{\"label\":\"b\",\"label_\":\"y\"}"));
        Assertions.assertNull(AuditJson.differingPaths(
                "{\"label\":\"a\",\"label_\":\"x\"}", "{\"label\":\"a\",\"label_\":\"y\"}"));
        Assertions.assertNull(AuditJson.differingPaths(
                "{\"items\":[{\"Label\":\"a\",\"label\":\"x\"}]}", "{\"items\":[{\"Label\":\"a\",\"label\":\"y\"}]}"));
        Assertions.assertEquals(Set.of("/title"), AuditJson.differingPaths(
                "{\"label\":\"a\",\"label_\":\"x\",\"title\":\"t\"}",
                "{\"label\":\"a\",\"label_\":\"x\",\"title\":\"u\"}"));
    }

    @Test
    public void differingPaths_leavesOutPositionsInAnArray() {
        Assertions.assertEquals(Set.of("/items/name"), AuditJson.differingPaths(
                "{\"items\":[{\"name\":\"a\"},{\"name\":\"b\"}]}",
                "{\"items\":[{\"name\":\"a\"},{\"name\":\"c\"}]}"));
        Assertions.assertEquals(Set.of("/tags"), AuditJson.differingPaths(
                "{\"tags\":[\"a\",\"b\"]}", "{\"tags\":[\"a\",\"c\"]}"));
    }

    @Test
    public void differingPaths_arrayThatChangedLength_differsAsAWhole() {
        Assertions.assertEquals(Set.of("/items"), AuditJson.differingPaths(
                "{\"items\":[{\"name\":\"a\"}]}", "{\"items\":[{\"name\":\"a\"},{\"name\":\"b\"}]}"));
    }

    @Test
    public void differingPaths_absentAndNullAreTheSame() {
        Assertions.assertEquals(Set.of(), AuditJson.differingPaths("{\"a\":null,\"b\":1}", "{\"b\":1}"));
    }

    @Test
    public void differingPaths_objectSetOrCleared_namesEachFieldItHolds() {
        Assertions.assertEquals(Set.of("/seen", "/unseen"),
                AuditJson.differingPaths(null, "{\"seen\":\"s\",\"unseen\":\"u\",\"empty\":null}"));
        Assertions.assertEquals(Set.of("/inner/a"), AuditJson.differingPaths("{\"inner\":{\"a\":1}}", "{\"inner\":null}"));
    }

    @Test
    public void differingPaths_sameText_isEmpty_andUnreadableTextIsNull() {
        Assertions.assertEquals(Set.of(), AuditJson.differingPaths("{\"a\":[1,2]}", "{\"a\":[1,2]}"));
        Assertions.assertNull(AuditJson.differingPaths("{not json", "{}"));
    }
}
