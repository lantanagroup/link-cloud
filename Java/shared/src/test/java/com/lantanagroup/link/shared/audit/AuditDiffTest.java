package com.lantanagroup.link.shared.audit;

import ch.qos.logback.classic.Level;
import ch.qos.logback.classic.Logger;
import ch.qos.logback.classic.spi.ILoggingEvent;
import ch.qos.logback.core.read.ListAppender;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.Assertions;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.slf4j.LoggerFactory;
import org.springframework.data.annotation.CreatedDate;
import org.springframework.data.annotation.LastModifiedDate;
import org.springframework.data.annotation.Version;

import java.math.BigDecimal;
import java.sql.Timestamp;
import java.util.Date;
import java.util.List;
import java.util.Map;
import java.util.Set;

public class AuditDiffTest {
    private final AuditDiff diff = new AuditDiff(new AuditMasking(List.of()));

    public static class Category {
        private String title;
        private boolean enabled;

        public Category(String title, boolean enabled) {
            this.title = title;
            this.enabled = enabled;
        }

        public String getTitle() {
            return title;
        }

        public void setTitle(String title) {
            this.title = title;
        }

        public boolean isEnabled() {
            return enabled;
        }

        public void setEnabled(boolean enabled) {
            this.enabled = enabled;
        }
    }

    public static class SpecialCategory extends Category {
        private String extra;

        public SpecialCategory(String title, String extra) {
            super(title, true);
            this.extra = extra;
        }

        public String getExtra() {
            return extra;
        }
    }

    public static class Inner {
        public String getName() {
            return "inner";
        }
    }

    public static class Complex {
        private final List<String> rules;
        private final byte[] content;
        private final Inner inner;

        public Complex(List<String> rules, byte[] content, Inner inner) {
            this.rules = rules;
            this.content = content;
            this.inner = inner;
        }

        public List<String> getRules() {
            return rules;
        }

        public byte[] getContent() {
            return content;
        }

        public Inner getInner() {
            return inner;
        }
    }

    public static class Bookkeeping {
        private final Date lastUpdated;
        private final long version;
        private final Date created;
        private final Date modified;

        public Bookkeeping(Date lastUpdated, long version, Date created, Date modified) {
            this.lastUpdated = lastUpdated;
            this.version = version;
            this.created = created;
            this.modified = modified;
        }

        public Date getLastUpdated() {
            return lastUpdated;
        }

        @Version
        public long getVersion() {
            return version;
        }

        @CreatedDate
        public Date getCreated() {
            return created;
        }

        public Date getModified() {
            return modified;
        }
    }

    public static class FieldBookkeeping {
        @Version
        private final long version;
        @LastModifiedDate
        private final Date modified;

        public FieldBookkeeping(long version, Date modified) {
            this.version = version;
            this.modified = modified;
        }

        public long getVersion() {
            return version;
        }

        public Date getModified() {
            return modified;
        }
    }

    public static class Secrets {
        private final String password;
        private final String signingKey;
        @AuditMask
        private final String email;
        private final String title;

        public Secrets(String password, String signingKey, String email, String title) {
            this.password = password;
            this.signingKey = signingKey;
            this.email = email;
            this.title = title;
        }

        public String getPassword() {
            return password;
        }

        public String getSigningKey() {
            return signingKey;
        }

        public String getEmail() {
            return email;
        }

        public String getTitle() {
            return title;
        }
    }

    public static class Dated {
        private final Date when;

        public Dated(Date when) {
            this.when = when;
        }

        public Date getWhen() {
            return when;
        }
    }

    public static class Unrelated {
        public String getTitle() {
            return "x";
        }
    }

    public static class Fragile {
        private final String name;
        private final boolean fail;

        public Fragile(String name, boolean fail) {
            this.name = name;
            this.fail = fail;
        }

        public String getName() {
            return name;
        }

        public String getBroken() {
            if (fail) {
                throw new IllegalStateException("boom");
            }
            return "ok";
        }
    }

    public static class Priced {
        private final BigDecimal price;
        private final Integer count;

        public Priced(BigDecimal price, Integer count) {
            this.price = price;
            this.count = count;
        }

        public BigDecimal getPrice() {
            return price;
        }

        public Integer getCount() {
            return count;
        }
    }

    public static class GetterMasked {
        private final String pin;

        public GetterMasked(String pin) {
            this.pin = pin;
        }

        @AuditMask
        public String getPin() {
            return pin;
        }
    }

    // A Lombok-style field: the bean property of getEMail() is "EMail", the field is "eMail".
    public static class CaseDiffering {
        @AuditMask
        private final String eMail;

        public CaseDiffering(String eMail) {
            this.eMail = eMail;
        }

        public String getEMail() {
            return eMail;
        }
    }

    /** A marked field that is not a simple value, whose property name differs from the field's in case. */
    public static class CaseDifferingBytes {
        @AuditMask
        private final byte[] vAlue;

        public CaseDifferingBytes(byte[] vAlue) {
            this.vAlue = vAlue;
        }

        public byte[] getVAlue() {
            return vAlue;
        }
    }

    /** A bookkeeping property whose getter, not its field, carries the mark. */
    public static class MaskedStamp {
        private final String modified;
        private final String label;

        public MaskedStamp(String modified, String label) {
            this.modified = modified;
            this.label = label;
        }

        @AuditMask
        @org.springframework.data.annotation.LastModifiedDate
        public String getModified() {
            return modified;
        }

        public String getLabel() {
            return label;
        }
    }

    /** The same bookkeeping property with no mark on it. */
    public static class PlainStamp {
        private final String modified;

        public PlainStamp(String modified) {
            this.modified = modified;
        }

        @org.springframework.data.annotation.LastModifiedDate
        public String getModified() {
            return modified;
        }
    }

    public static class Renamed {
        @AuditMask
        private final String socialSecurityNumber;

        public Renamed(String socialSecurityNumber) {
            this.socialSecurityNumber = socialSecurityNumber;
        }

        public String getSsn() {
            return socialSecurityNumber;
        }
    }

    /** A marked field whose getter has another name, beside a property with its own field and a computed one. */
    public static class Mixed {
        @AuditMask
        private final String socialSecurityNumber;
        private final String name;

        public Mixed(String socialSecurityNumber, String name) {
            this.socialSecurityNumber = socialSecurityNumber;
            this.name = name;
        }

        public String getSsn() {
            return socialSecurityNumber;
        }

        public String getName() {
            return name;
        }

        public String getInitial() {
            return name.substring(0, 1);
        }
    }

    /**
     * A marked field shown by a getter that is named after another, unmarked field: the getter's name says
     * nothing about what it returns.
     */
    public static class Shadowed {
        @AuditMask
        private final String socialSecurityNumber;
        private final String ssn;

        public Shadowed(String socialSecurityNumber) {
            this.socialSecurityNumber = socialSecurityNumber;
            this.ssn = "unused";
        }

        public String getSsn() {
            return socialSecurityNumber;
        }
    }

    /** A marked field with a getter of its own name beside an unmarked one: the mark is placed. */
    public static class Placed {
        @AuditMask
        private final String pin;
        private final String label;

        public Placed(String pin, String label) {
            this.pin = pin;
            this.label = label;
        }

        public String getPin() {
            return pin;
        }

        public String getLabel() {
            return label;
        }
    }

    /** A marked field with a setter and no getter: nothing readable is named after it. */
    public static class WriteOnly {
        @AuditMask
        private String pin;
        private final String label;

        public WriteOnly(String pin, String label) {
            this.pin = pin;
            this.label = label;
        }

        public void setPin(String pin) {
            this.pin = pin;
        }

        public String getLabel() {
            return label + pin.length();
        }
    }

    /** A marked field with no getter at all, beside a property with a field and a getter of its own. */
    public static class Sealed {
        @AuditMask
        private final String pin;
        private final String label;

        public Sealed(String pin, String label) {
            this.pin = pin;
            this.label = label;
        }

        public String getLabel() {
            return label;
        }
    }

    public static class HeldDetail {
        private final String value;

        public HeldDetail(String value) {
            this.value = value;
        }

        public String getValue() {
            return value;
        }
    }

    /** A marked field holding an object, shown by a getter of another name. */
    public static class Holder {
        @AuditMask
        private final HeldDetail secretInner;

        public Holder(HeldDetail secretInner) {
            this.secretInner = secretInner;
        }

        public HeldDetail getPayload() {
            return secretInner;
        }
    }

    /** An id that must not be shown, kept in a field with no getter. */
    public static class FieldOnlyMaskedKey {
        @AuditMask
        private final String code;
        private final String label;

        public FieldOnlyMaskedKey(String code, String label) {
            this.code = code;
            this.label = label;
        }

        public String getLabel() {
            return label;
        }
    }

    /** Two kinds of item one list can hold: one shows its label through a getter, the other keeps it in a field. */
    public static class LabelByGetter {
        private final String label;

        public LabelByGetter(String label) {
            this.label = label;
        }

        public String getLabel() {
            return label;
        }
    }

    public static class LabelByField {
        public String label;

        public LabelByField(String label) {
            this.label = label;
        }

        public String getKind() {
            return "field";
        }
    }

    /** A class whose subclass marks a getter it overrides. */
    public static class Tagged {
        private final String label;

        public Tagged(String label) {
            this.label = label;
        }

        public String getLabel() {
            return label;
        }
    }

    public static class SealedTagged extends Tagged {
        public SealedTagged(String label) {
            super(label);
        }

        @Override
        @AuditMask
        public String getLabel() {
            return super.getLabel();
        }
    }

    /** An id made of two values, one of which must not be shown, written as one text that shows both. */
    public static class WingAndPin {
        private final String wing;
        @AuditMask
        private final String pin;

        public WingAndPin(String wing, String pin) {
            this.wing = wing;
            this.pin = pin;
        }

        public String getWing() {
            return wing;
        }

        public String getPin() {
            return pin;
        }

        @Override
        public String toString() {
            return wing + "/" + pin;
        }
    }

    /** An id made of two ordinary values. */
    public static class WingAndRoom {
        private final String wing;
        private final int room;

        public WingAndRoom(String wing, int room) {
            this.wing = wing;
            this.room = room;
        }

        public String getWing() {
            return wing;
        }

        public int getRoom() {
            return room;
        }

        @Override
        public String toString() {
            return wing + "/" + room;
        }
    }

    /** An ordinary id kept in a field with no getter. */
    public static class FieldOnlyKey {
        private final Long id;
        private final String label;

        public FieldOnlyKey(Long id, String label) {
            this.id = id;
            this.label = label;
        }

        public String getLabel() {
            return label;
        }
    }

    private final Logger diffLogger = (Logger) LoggerFactory.getLogger(AuditDiff.class);
    private final ListAppender<ILoggingEvent> logs = new ListAppender<>();
    private Level previousLevel;

    @BeforeEach
    public void captureLogs() {
        logs.start();
        previousLevel = diffLogger.getLevel();
        diffLogger.setLevel(Level.DEBUG);
        diffLogger.addAppender(logs);
        diffLogger.setAdditive(false);
    }

    @AfterEach
    public void releaseLogs() {
        diffLogger.detachAppender(logs);
        diffLogger.setAdditive(true);
        diffLogger.setLevel(previousLevel);
    }

    private List<ILoggingEvent> logged(Level level) {
        return logs.list.stream().filter(e -> e.getLevel() == level).toList();
    }

    @Test
    public void auditMaskOnGetter_masksTheProperty() {
        Assertions.assertEquals(List.of(new PropertyChange("Pin", AuditMasking.REDACTED, AuditMasking.REDACTED)),
                diff.diff(new GetterMasked("1111"), new GetterMasked("2222")));
    }

    @Test
    public void auditMaskOnFieldDifferingOnlyInCase_masksTheProperty() {
        Assertions.assertEquals(List.of(new PropertyChange("EMail", AuditMasking.REDACTED, AuditMasking.REDACTED)),
                diff.diff(new CaseDiffering("a@x"), new CaseDiffering("b@x")));
        Assertions.assertTrue(logged(Level.WARN).isEmpty());
    }

    /**
     * The mark cannot be matched to the getter, so the class's properties are masked: the value must not get
     * out because of how a getter is named.
     */
    @Test
    public void auditMaskOnFieldWithNoMatchingProperty_masksTheGetterThatShowsIt_andWarnsOncePerClass() {
        List<PropertyChange> first = diff.diff(new Renamed("111-11-1111"), new Renamed("222-22-2222"));
        List<PropertyChange> second = diff.diff(new Renamed("333-33-3333"), new Renamed("444-44-4444"));

        List<PropertyChange> masked =
                List.of(new PropertyChange("Ssn", AuditMasking.REDACTED, AuditMasking.REDACTED));
        Assertions.assertEquals(masked, first);
        Assertions.assertEquals(masked, second);
        List<ILoggingEvent> warnings = logged(Level.WARN);
        Assertions.assertEquals(1, warnings.size());
        String message = warnings.get(0).getFormattedMessage();
        Assertions.assertTrue(message.contains(Renamed.class.getName()), message);
        Assertions.assertTrue(message.contains("socialSecurityNumber"), message);
        Assertions.assertTrue(message.contains("put on the getter"), message);
        Assertions.assertTrue(message.contains("a getter of its own name"), message);
        Assertions.assertFalse(message.contains("masks nothing"), message);
        for (String value : List.of("111-11-1111", "222-22-2222", "333-33-3333", "444-44-4444")) {
            Assertions.assertFalse(message.contains(value), message);
        }
    }

    /**
     * A getter named after another field can still return the marked one, so a field of the getter's own name
     * does not spare it.
     */
    @Test
    public void auditMaskOnFieldShownByAGetterNamedAfterAnotherField_masksIt() {
        Assertions.assertEquals(
                List.of(new PropertyChange("Ssn", AuditMasking.REDACTED, AuditMasking.REDACTED)),
                diff.diff(new Shadowed("111-11-1111"), new Shadowed("222-22-2222")));
        Assertions.assertEquals(1, logged(Level.WARN).size());
    }

    /** Nothing says which getter shows the field, so every property of the class is masked, whatever backs it. */
    @Test
    public void auditMaskOnFieldWithNoMatchingProperty_masksEveryPropertyOfTheClass() {
        List<PropertyChange> changes =
                diff.diff(new Mixed("111-11-1111", "Ada"), new Mixed("222-22-2222", "Grace"));

        Assertions.assertEquals(Set.of(
                new PropertyChange("Name", AuditMasking.REDACTED, AuditMasking.REDACTED),
                new PropertyChange("Ssn", AuditMasking.REDACTED, AuditMasking.REDACTED),
                new PropertyChange("Initial", AuditMasking.REDACTED, AuditMasking.REDACTED)), Set.copyOf(changes));
        Assertions.assertEquals(3, changes.size());
    }

    /** The same holds when the marked field has no getter at all: another getter may be returning it. */
    @Test
    public void auditMaskOnFieldWithNoGetterAtAll_masksEveryPropertyOfTheClass_andWarns() {
        Assertions.assertEquals(
                List.of(new PropertyChange("Label", AuditMasking.REDACTED, AuditMasking.REDACTED)),
                diff.diff(new Sealed("1111", "Main"), new Sealed("2222", "Spare")));
        Assertions.assertEquals(1, logged(Level.WARN).size());
    }

    /** A setter shows nothing, so a marked field with only a setter is as unplaced as one with no accessor. */
    @Test
    public void auditMaskOnFieldWithOnlyASetter_masksEveryPropertyOfTheClass() {
        Assertions.assertEquals(
                List.of(new PropertyChange("Label", AuditMasking.REDACTED, AuditMasking.REDACTED)),
                diff.diff(new WriteOnly("1111", "Main"), new WriteOnly("22222", "Main")));
        Assertions.assertEquals(1, logged(Level.WARN).size());
    }

    /** The way out the warning names: a getter of the field's own name places the mark, and the rest is shown. */
    @Test
    public void auditMaskOnFieldGivenAGetterOfItsOwnName_masksThatPropertyOnly_andDoesNotWarn() {
        List<PropertyChange> changes = diff.diff(new Placed("1111", "Main"), new Placed("2222", "Spare"));

        Assertions.assertEquals(Set.of(
                new PropertyChange("Pin", AuditMasking.REDACTED, AuditMasking.REDACTED),
                new PropertyChange("Label", "Main", "Spare")), Set.copyOf(changes));
        Assertions.assertEquals(2, changes.size());
        Assertions.assertTrue(logged(Level.WARN).isEmpty());
    }

    /** The same holds for a getter that returns an object: everything read inside it is masked. */
    @Test
    public void auditMaskOnFieldHoldingAnObject_shownByAGetterOfAnotherName_masksWhatIsInside() {
        AuditDiff.ObjectChanges changes = diff.objectChanges(
                new Holder(new HeldDetail("111-11-1111")), new Holder(new HeldDetail("222-22-2222")), "7", false);

        Assertions.assertNotNull(changes);
        Assertions.assertEquals(
                List.of(new PropertyChange("Value", AuditMasking.REDACTED, AuditMasking.REDACTED, "HeldDetail", "7")),
                changes.changes());
    }

    /** The row key is the id as text, so a masked id must not become one, getter or no getter. */
    @Test
    public void rowKey_ofAMaskedIdWithNoGetter_isRedacted() {
        Assertions.assertEquals(AuditMasking.REDACTED, diff.rowKey(FieldOnlyMaskedKey.class, "code", "c-8f3a91"));
    }

    /**
     * The items share their list's path, so the label one item shows through a getter would count as read for
     * the item that keeps its label in a field, and that item's change would be left out. A list holding
     * items of different classes is not read item by item, and the caller reports the column as one value.
     */
    @Test
    public void objectChanges_ofAListHoldingItemsOfDifferentClasses_isNotReadItemByItem() {
        List<Object> before = List.of(new LabelByGetter("a"), new LabelByField("x"));
        List<Object> after = List.of(new LabelByGetter("b"), new LabelByField("y"));

        Assertions.assertNull(diff.objectChanges(before, after, "1", false));
    }

    @Test
    public void objectChanges_ofAListHoldingItemsOfOneClass_isReadItemByItem() {
        List<Object> before = List.of(new LabelByGetter("a"), new LabelByGetter("x"));
        List<Object> after = List.of(new LabelByGetter("b"), new LabelByGetter("y"));

        Assertions.assertEquals(List.of(
                new PropertyChange("Label", "a", "b", "LabelByGetter", "1|1"),
                new PropertyChange("Label", "x", "y", "LabelByGetter", "1|2")),
                diff.objectChanges(before, after, "1", false).changes());
    }

    /**
     * The id property is not marked, and one value inside the id is. The id is written as one text that shows
     * every value in it, so the key is masked.
     */
    @Test
    public void rowKey_ofACompositeIdHoldingAMaskedValue_isRedacted() {
        Assertions.assertEquals(AuditMasking.REDACTED,
                diff.rowKey(FieldOnlyKey.class, "id", new WingAndPin("east", "1234")));
    }

    @Test
    public void rowKey_ofAnOrdinaryCompositeId_isItsText() {
        Assertions.assertEquals("east/12", diff.rowKey(FieldOnlyKey.class, "id", new WingAndRoom("east", 12)));
    }

    /**
     * The two are compared as the parent, which does not mask the property, and each value comes from its own
     * getter: the subclass's is marked, so the value it returns must not be shown, whichever side it is on.
     */
    @Test
    public void diff_parentAgainstASubclassThatMasksAGetter_masksTheProperty() {
        List<PropertyChange> masked = List.of(
                new PropertyChange("Label", AuditMasking.REDACTED, AuditMasking.REDACTED));

        Assertions.assertEquals(masked, diff.diff(new Tagged("plain"), new SealedTagged("sealed")));
        Assertions.assertEquals(masked, diff.diff(new SealedTagged("sealed"), new Tagged("plain")));
        Assertions.assertEquals(List.of(new PropertyChange("Label", "a", "b")),
                diff.diff(new Tagged("a"), new Tagged("b")), "the parent alone is not masked");
    }

    /** The same where the two are read field by field out of one column. */
    @Test
    public void objectChanges_parentAgainstASubclassThatMasksAGetter_masksTheProperty() {
        List<PropertyChange> masked = List.of(
                new PropertyChange("Label", AuditMasking.REDACTED, AuditMasking.REDACTED, "Tagged", "1"));

        Assertions.assertEquals(masked,
                diff.objectChanges(new Tagged("plain"), new SealedTagged("sealed"), "1", false).changes());
        Assertions.assertEquals(masked,
                diff.objectChanges(new SealedTagged("sealed"), new Tagged("plain"), "1", false).changes());
    }

    @Test
    public void rowKey_ofAnOrdinaryIdWithNoGetter_isTheIdAsText() {
        Assertions.assertEquals("7", diff.rowKey(FieldOnlyKey.class, "id", 7L));
    }

    /**
     * A property that is not a simple value is described on its own, outside the class scan, and its field is
     * matched there as the scan matches one: ignoring case.
     */
    @Test
    public void auditMaskOnFieldDifferingOnlyInCase_masksAPropertyThatIsNotASimpleValue() {
        Assertions.assertTrue(diff.isMasked(CaseDifferingBytes.class, "VAlue"));

        AuditDiff.ObjectChanges changes = diff.objectChanges(
                new CaseDifferingBytes(new byte[] {1, 2, 3}), new CaseDifferingBytes(new byte[] {4, 5, 6}), "7", false);

        Assertions.assertNotNull(changes);
        Assertions.assertEquals(List.of(new PropertyChange(
                "VAlue", AuditMasking.REDACTED, AuditMasking.REDACTED, "CaseDifferingBytes", "7")), changes.changes());
        Assertions.assertTrue(logged(Level.WARN).isEmpty());
    }

    private static com.fasterxml.jackson.databind.JsonNode tree(String json) {
        try {
            return new com.fasterxml.jackson.databind.ObjectMapper().readTree(json);
        } catch (com.fasterxml.jackson.core.JsonProcessingException e) {
            throw new IllegalStateException(e);
        }
    }

    /** A JSON tree is shown as one value, so a secret-like name anywhere in it means it must not be shown. */
    @Test
    public void hidesValues_ofAJsonTree_looksAtItsNames() {
        Assertions.assertTrue(diff.hidesValues(tree("{\"password\":\"hunter2\"}")));
        Assertions.assertTrue(diff.hidesValues(tree("{\"outer\":{\"apiKey\":\"k-1\"}}")));
        Assertions.assertTrue(diff.hidesValues(tree("[{\"label\":\"a\"},{\"token\":\"t-1\"}]")));
        Assertions.assertTrue(diff.hidesValues(Map.of("settings", tree("{\"password\":\"hunter2\"}"))));
    }

    @Test
    public void hidesValues_ofAJsonTreeWithNoSecretLikeName_isFalse() {
        Assertions.assertFalse(diff.hidesValues(tree("{\"label\":\"a\",\"inner\":{\"count\":2},\"tags\":[\"x\"]}")));
        Assertions.assertFalse(diff.hidesValues(tree("[1,2,3]")));
        Assertions.assertFalse(diff.hidesValues(tree("\"password\"")));
    }

    /**
     * A bookkeeping property is left out of the changes reported field by field, but it is stored, so one value
     * holding the object would show it: a mark on its getter must be seen.
     */
    @Test
    public void hidesValues_seesAMarkOnTheGetterOfABookkeepingProperty() {
        Assertions.assertTrue(diff.hidesValues(new MaskedStamp("ada", "Main")));
        Assertions.assertFalse(diff.hidesValues(new PlainStamp("ada")));
    }

    @Test
    public void bookkeepingPropertyWithAMarkedGetter_isStillLeftOutOfTheChanges() {
        Assertions.assertEquals(List.of(new PropertyChange("Label", "Main", "Spare")),
                diff.diff(new MaskedStamp("ada", "Main"), new MaskedStamp("grace", "Spare")));
    }

    @Test
    public void getterThatThrows_warnsOnce_thenStaysQuiet() {
        diff.diff(new Fragile("a", true), new Fragile("b", true));
        diff.diff(new Fragile("c", true), new Fragile("d", true));

        Assertions.assertEquals(1, logged(Level.WARN).size());
        Assertions.assertTrue(logged(Level.WARN).get(0).getFormattedMessage().contains("broken"));
        Assertions.assertEquals(1, logged(Level.DEBUG).stream()
                .filter(e -> e.getFormattedMessage().contains("getter failed")).count());
    }

    @Test
    public void diff_reportsOnlyChangedSimpleProperties() {
        List<PropertyChange> changes = diff.diff(new Category("Old", true), new Category("New", true));

        Assertions.assertEquals(List.of(new PropertyChange("Title", "Old", "New", null, null)), changes);
    }

    @Test
    public void diff_skipsCollectionsArraysAndAssociations() {
        Complex before = new Complex(List.of("a"), new byte[]{1}, new Inner());
        Complex after = new Complex(List.of("b"), new byte[]{2}, new Inner());

        Assertions.assertTrue(diff.diff(before, after).isEmpty());
    }

    @Test
    public void diff_skipsTimestampNamesAndSpringDataBookkeeping() {
        Date a = new Date(1_000_000L);
        Date b = new Date(2_000_000L);

        // lastUpdated is a timestamp name, version and created are annotated on the getter; "modified" is
        // neither, so it is the one property reported
        Assertions.assertEquals(List.of(new PropertyChange("Modified", "1970-01-01T00:16:40Z", "1970-01-01T00:33:20Z")),
                diff.diff(new Bookkeeping(a, 1, a, a), new Bookkeeping(b, 2, b, b)));
        Assertions.assertTrue(diff.diff(new FieldBookkeeping(1, a), new FieldBookkeeping(2, b)).isEmpty());
    }

    @Test
    public void diff_masksByNameByPatternAndByAnnotation() {
        List<PropertyChange> changes = diff.diff(new Secrets("p1", "k1", "a@x", "t"), new Secrets("p2", "k2", "b@x", "t"));

        Assertions.assertEquals(3, changes.size());
        for (PropertyChange change : changes) {
            Assertions.assertEquals(AuditMasking.REDACTED, change.initialPropertyValue(), change.propertyName());
            Assertions.assertEquals(AuditMasking.REDACTED, change.newPropertyValue(), change.propertyName());
        }
        Assertions.assertEquals(List.of("Email", "Password", "SigningKey"),
                changes.stream().map(PropertyChange::propertyName).sorted().toList());
    }

    @Test
    public void diff_maskedUnchangedProperty_isNotReported() {
        Assertions.assertTrue(diff.diff(new Secrets("p", "k", "a@x", "t"), new Secrets("p", "k", "a@x", "t")).isEmpty());
    }

    @Test
    public void diff_eitherNull_isEmpty() {
        Assertions.assertTrue(diff.diff(null, new Category("a", true)).isEmpty());
        Assertions.assertTrue(diff.diff(new Category("a", true), null).isEmpty());
        Assertions.assertTrue(diff.diff(null, null).isEmpty());
    }

    @Test
    public void diff_sqlTimestampAgainstEqualDate_isNotAChange() {
        Timestamp loaded = new Timestamp(1_700_000_000_000L);
        Date parsed = new Date(1_700_000_000_000L);

        Assertions.assertTrue(diff.diff(new Dated(loaded), new Dated(parsed)).isEmpty());
        Assertions.assertTrue(diff.diff(new Dated(parsed), new Dated(loaded)).isEmpty());
    }

    @Test
    public void diff_unrelatedClasses_isEmptyAndDoesNotThrow() {
        Assertions.assertDoesNotThrow(() -> Assertions.assertTrue(diff.diff(new Category("a", true), new Unrelated()).isEmpty()));
    }

    @Test
    public void diff_subclassAgainstParent_comparesParentProperties() {
        List<PropertyChange> changes = diff.diff(new SpecialCategory("Old", "x"), new Category("New", true));

        Assertions.assertEquals(List.of(new PropertyChange("Title", "Old", "New")), changes);
    }

    @Test
    public void diff_getterThatThrows_isSkippedAndOthersReported() {
        List<PropertyChange> changes = diff.diff(new Fragile("a", true), new Fragile("b", true));

        Assertions.assertEquals(List.of(new PropertyChange("Name", "a", "b")), changes);
    }

    @Test
    public void diff_nullToValue_reportsEmptyStringAsOld() {
        List<PropertyChange> changes = diff.diff(new Priced(null, null), new Priced(null, 5));

        Assertions.assertEquals(List.of(new PropertyChange("Count", "", "5")), changes);
    }

    @Test
    public void diff_bigDecimalDifferingOnlyInScale_isNotAChange() {
        Assertions.assertTrue(diff.diff(new Priced(new BigDecimal("1.0"), 1), new Priced(new BigDecimal("1.00"), 1)).isEmpty());
        Assertions.assertEquals(1, diff.diff(new Priced(new BigDecimal("1.0"), 1), new Priced(new BigDecimal("1.5"), 1)).size());
    }

    @Test
    public void single_equalValues_isStillRecorded() {
        Assertions.assertEquals(new PropertyChange("Count", "1", "1"), diff.single("Count", 1, 1));
    }

    @Test
    public void single_nameIsRecordedAsGiven() {
        Assertions.assertEquals("status", diff.single("status", "a", "b").propertyName());
    }

    @Test
    public void single_timestampName_isRecorded() {
        Assertions.assertEquals(new PropertyChange("LastUpdated", "a", "b"), diff.single("LastUpdated", "a", "b"));
    }

    @Test
    public void single_masksByName() {
        Assertions.assertEquals(new PropertyChange("password", "[redacted]", "[redacted]"),
                diff.single("password", "a", "b"));
        Assertions.assertEquals(new PropertyChange("signingKey", "[redacted]", "[redacted]"),
                diff.single("signingKey", "a", "b"));
    }
}
