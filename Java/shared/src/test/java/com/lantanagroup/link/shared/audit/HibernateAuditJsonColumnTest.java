package com.lantanagroup.link.shared.audit;

import jakarta.persistence.Embeddable;
import jakarta.persistence.Embedded;
import jakarta.persistence.Entity;
import jakarta.persistence.EntityManagerFactory;
import jakarta.persistence.Id;
import org.hibernate.Session;
import org.hibernate.SessionFactory;
import org.hibernate.Transaction;
import org.hibernate.annotations.JdbcTypeCode;
import org.hibernate.cfg.Configuration;
import org.hibernate.type.SqlTypes;
import org.junit.jupiter.api.AfterAll;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.Assertions;
import org.junit.jupiter.api.BeforeAll;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.support.DefaultListableBeanFactory;
import org.springframework.mock.web.MockHttpServletRequest;
import org.springframework.web.context.request.RequestContextHolder;
import org.springframework.web.context.request.ServletRequestAttributes;

import java.util.ArrayList;
import java.util.Date;
import java.util.List;
import java.util.function.Consumer;

/**
 * Runs {@link HibernateAuditChangeListener} against a real Hibernate session for objects kept in a JSON column,
 * which are reported field by field the way the .NET services report an object they own and store as JSON.
 */
public class HibernateAuditJsonColumnTest {
    private static SessionFactory sessionFactory;

    private MockHttpServletRequest request;

    /**
     * An object kept as JSON, the shape Tenant's {@code ScheduledReports} has. It does not say when two of it
     * are equal, as such classes rarely do.
     */
    public static class Schedule {
        private String name;
        private String[] daily;
        @AuditMask
        private String token;
        private Date updatedAt;
        private Window window;

        public Schedule() {
        }

        Schedule(String name, String... daily) {
            this.name = name;
            this.daily = daily;
        }

        public String getName() {
            return name;
        }

        public void setName(String name) {
            this.name = name;
        }

        public String[] getDaily() {
            return daily;
        }

        public void setDaily(String[] daily) {
            this.daily = daily;
        }

        public String getToken() {
            return token;
        }

        public void setToken(String token) {
            this.token = token;
        }

        public Date getUpdatedAt() {
            return updatedAt;
        }

        public void setUpdatedAt(Date updatedAt) {
            this.updatedAt = updatedAt;
        }

        public Window getWindow() {
            return window;
        }

        public void setWindow(Window window) {
            this.window = window;
        }
    }

    /** An object inside an object kept as JSON, and one kept as JSON on its own. */
    public static class Window {
        private Integer startHour;
        private Integer endHour;

        public Window() {
        }

        Window(Integer startHour, Integer endHour) {
            this.startHour = startHour;
            this.endHour = endHour;
        }

        public Integer getStartHour() {
            return startHour;
        }

        public void setStartHour(Integer startHour) {
            this.startHour = startHour;
        }

        public Integer getEndHour() {
            return endHour;
        }

        public void setEndHour(Integer endHour) {
            this.endHour = endHour;
        }
    }

    /** One of a list of objects kept as JSON, the shape Notification's {@code Channels} has. */
    public static class Channel {
        private String name;
        private Boolean enabled;

        public Channel() {
        }

        Channel(String name, Boolean enabled) {
            this.name = name;
            this.enabled = enabled;
        }

        public String getName() {
            return name;
        }

        public void setName(String name) {
            this.name = name;
        }

        public Boolean getEnabled() {
            return enabled;
        }

        public void setEnabled(Boolean enabled) {
            this.enabled = enabled;
        }
    }

    /** One of a list of objects kept as JSON, with a field that must not be shown. */
    public static class Recipient {
        private String label;
        @AuditMask
        private String email;

        public Recipient() {
        }

        Recipient(String label, String email) {
            this.label = label;
            this.email = email;
        }

        public String getLabel() {
            return label;
        }

        public void setLabel(String label) {
            this.label = label;
        }

        public String getEmail() {
            return email;
        }

        public void setEmail(String email) {
            this.email = email;
        }
    }

    /** A record has no getters to read fields through. */
    public record Limits(int low, int high) {
    }

    /** A record with a component that must not be shown. */
    public record Access(String user, @AuditMask String secret) {
    }

    /** A field written to the JSON without a getter, which must not be shown. */
    public static class Vault {
        private String label;
        @AuditMask
        @com.fasterxml.jackson.annotation.JsonProperty
        private String pin;

        public Vault() {
        }

        Vault(String label, String pin) {
            this.label = label;
            this.pin = pin;
        }

        public String getLabel() {
            return label;
        }

        public void setLabel(String label) {
            this.label = label;
        }

        void changePin(String pin) {
            this.pin = pin;
        }
    }

    /** Neither has a class whose fields are public. */
    public static class Flags {
        public String mode;
        public boolean strict;
    }

    /** A getter and a field with no getter whose stored names differ only in a separator. */
    public static class Twin {
        private String label;
        public String label_;

        public Twin() {
        }

        Twin(String label, String other) {
            this.label = label;
            this.label_ = other;
        }

        public String getLabel() {
            return label;
        }

        public void setLabel(String label) {
            this.label = label;
        }
    }

    /** An object that calls itself equal to any other with the same key, whatever else differs. */
    public static class Keyed {
        private int key;
        private String label;

        public Keyed() {
        }

        Keyed(int key, String label) {
            this.key = key;
            this.label = label;
        }

        public int getKey() {
            return key;
        }

        public void setKey(int key) {
            this.key = key;
        }

        public String getLabel() {
            return label;
        }

        public void setLabel(String label) {
            this.label = label;
        }

        @Override
        public boolean equals(Object other) {
            return other instanceof Keyed keyed && keyed.key == key;
        }

        @Override
        public int hashCode() {
            return Integer.hashCode(key);
        }
    }

    /**
     * A property written in snake case and stored in camel case. The two read as one name, so the property is
     * read field by field; the masked name {@code ConnectionString} is the stored one.
     */
    public static class Dsn {
        private String host;
        @com.fasterxml.jackson.annotation.JsonProperty("connectionString")
        private String connection_string;

        public Dsn() {
        }

        Dsn(String host, String connection_string) {
            this.host = host;
            this.connection_string = connection_string;
        }

        public String getHost() {
            return host;
        }

        public void setHost(String host) {
            this.host = host;
        }

        public String getConnection_string() {
            return connection_string;
        }

        public void setConnection_string(String connection_string) {
            this.connection_string = connection_string;
        }
    }

    /** A property whose member has a harmless name and is stored under a secret-like one. */
    public static class Keyring {
        @com.fasterxml.jackson.annotation.JsonProperty("password")
        private String value;

        public Keyring() {
        }

        Keyring(String value) {
            this.value = value;
        }

        public String getValue() {
            return value;
        }

        public void setValue(String value) {
            this.value = value;
        }
    }

    /** An object with one getter and one field that is written to the JSON without one. */
    public static class Half {
        private String seen;
        @com.fasterxml.jackson.annotation.JsonProperty
        private String unseen;

        public Half() {
        }

        Half(String seen, String unseen) {
            this.seen = seen;
            this.unseen = unseen;
        }

        public String getSeen() {
            return seen;
        }

        public void setSeen(String seen) {
            this.seen = seen;
        }

        void changeUnseen(String unseen) {
            this.unseen = unseen;
        }
    }

    /** A timestamp, which is never reported, beside a field that is written to the JSON without a getter. */
    public static class Stamped {
        private Date updatedAt;
        @com.fasterxml.jackson.annotation.JsonProperty
        private String unseen;

        public Stamped() {
        }

        Stamped(Date updatedAt, String unseen) {
            this.updatedAt = updatedAt;
            this.unseen = unseen;
        }

        public Date getUpdatedAt() {
            return updatedAt;
        }

        public void setUpdatedAt(Date updatedAt) {
            this.updatedAt = updatedAt;
        }

        void changeUnseen(String unseen) {
            this.unseen = unseen;
        }
    }

    /** A field with a getter beside one that is not written to the JSON at all: it is private and has none. */
    public static class Tally {
        private int count;
        private String scratch;

        public Tally() {
        }

        Tally(int count) {
            this.count = count;
        }

        public int getCount() {
            return count;
        }

        public void setCount(int count) {
            this.count = count;
        }

        void scribble(String scratch) {
            this.scratch = scratch;
        }
    }

    /** A property stored under another name than its getter's. */
    public static class Alias {
        private String label;

        public Alias() {
        }

        Alias(String label) {
            this.label = label;
        }

        @com.fasterxml.jackson.annotation.JsonProperty("caption")
        public String getLabel() {
            return label;
        }

        @com.fasterxml.jackson.annotation.JsonProperty("caption")
        public void setLabel(String label) {
            this.label = label;
        }
    }

    @Embeddable
    public static class Extras {
        private String note;
        @JdbcTypeCode(SqlTypes.JSON)
        private Window quietHours;

        public Extras() {
        }

        Extras(String note, Window quietHours) {
            this.note = note;
            this.quietHours = quietHours;
        }

        public String getNote() {
            return note;
        }

        public void setNote(String note) {
            this.note = note;
        }

        public Window getQuietHours() {
            return quietHours;
        }

        public void setQuietHours(Window quietHours) {
            this.quietHours = quietHours;
        }
    }

    /** Stores text in lower case, so two values that differ only in case are stored as one. */
    public static class LowerCaseConverter implements jakarta.persistence.AttributeConverter<String, String> {
        @Override
        public String convertToDatabaseColumn(String text) {
            return text == null ? null : text.toLowerCase(java.util.Locale.ROOT);
        }

        @Override
        public String convertToEntityAttribute(String column) {
            return column;
        }
    }

    /** Writes a keyed object into one text column, label and all. */
    public static class KeyedConverter implements jakarta.persistence.AttributeConverter<Keyed, String> {
        @Override
        public String convertToDatabaseColumn(Keyed keyed) {
            return keyed == null ? null : keyed.getKey() + ":" + keyed.getLabel();
        }

        @Override
        public Keyed convertToEntityAttribute(String column) {
            if (column == null) {
                return null;
            }
            int colon = column.indexOf(':');
            return new Keyed(Integer.parseInt(column.substring(0, colon)), column.substring(colon + 1));
        }
    }

    /** A row whose update writes only the columns Hibernate found changed. */
    @Entity(name = "Sketch")
    @org.hibernate.annotations.DynamicUpdate
    public static class Sketch {
        @Id
        private Long id;
        private String title;
        @JdbcTypeCode(SqlTypes.JSON)
        private Keyed keyed;
        @jakarta.persistence.Convert(converter = KeyedConverter.class)
        private Keyed pinned;

        public Sketch() {
        }

        Sketch(Long id, String title) {
            this.id = id;
            this.title = title;
            this.keyed = new Keyed(1, "k-old");
            this.pinned = new Keyed(1, "p-old");
        }

        public Long getId() {
            return id;
        }

        public String getTitle() {
            return title;
        }

        public void setTitle(String title) {
            this.title = title;
        }

        public Keyed getKeyed() {
            return keyed;
        }

        public void setKeyed(Keyed keyed) {
            this.keyed = keyed;
        }

        public Keyed getPinned() {
            return pinned;
        }

        public void setPinned(Keyed pinned) {
            this.pinned = pinned;
        }
    }

    @Entity(name = "Plan")
    public static class Plan {
        @Id
        private Long id;
        private String title;
        @jakarta.persistence.Convert(converter = KeyedConverter.class)
        private Keyed pinned;
        @jakarta.persistence.Convert(converter = LowerCaseConverter.class)
        private String code;
        @JdbcTypeCode(SqlTypes.JSON)
        private Schedule schedule;
        @JdbcTypeCode(SqlTypes.JSON)
        @AuditMask
        private Window sealed;
        @JdbcTypeCode(SqlTypes.JSON)
        private List<Channel> channels;
        @JdbcTypeCode(SqlTypes.JSON)
        private List<Recipient> recipients;
        @JdbcTypeCode(SqlTypes.JSON)
        private Limits limits;
        @JdbcTypeCode(SqlTypes.JSON)
        private Flags flags;
        @JdbcTypeCode(SqlTypes.JSON)
        private Half half;
        @JdbcTypeCode(SqlTypes.JSON)
        private List<Half> halves;
        @JdbcTypeCode(SqlTypes.JSON)
        private Stamped stamped;
        @JdbcTypeCode(SqlTypes.JSON)
        private Tally tally;
        @JdbcTypeCode(SqlTypes.JSON)
        private Alias alias;
        @JdbcTypeCode(SqlTypes.JSON)
        private Keyring keyring;
        @JdbcTypeCode(SqlTypes.JSON)
        private Dsn dsn;
        @JdbcTypeCode(SqlTypes.JSON)
        private Keyed keyed;
        @JdbcTypeCode(SqlTypes.JSON)
        private Twin twin;
        @JdbcTypeCode(SqlTypes.JSON)
        private com.fasterxml.jackson.databind.JsonNode vaultTree;
        @JdbcTypeCode(SqlTypes.JSON)
        private com.fasterxml.jackson.databind.JsonNode remarks;
        @JdbcTypeCode(SqlTypes.JSON)
        private Access access;
        @JdbcTypeCode(SqlTypes.JSON)
        private Vault vault;
        @JdbcTypeCode(SqlTypes.JSON)
        private String raw;
        @Embedded
        private Extras extras;

        public Plan() {
        }

        Plan(Long id, String title) {
            this.id = id;
            this.title = title;
        }

        public Long getId() {
            return id;
        }

        public void setId(Long id) {
            this.id = id;
        }

        public String getTitle() {
            return title;
        }

        public void setTitle(String title) {
            this.title = title;
        }

        public Schedule getSchedule() {
            return schedule;
        }

        public void setSchedule(Schedule schedule) {
            this.schedule = schedule;
        }

        public Window getSealed() {
            return sealed;
        }

        public void setSealed(Window sealed) {
            this.sealed = sealed;
        }

        public List<Channel> getChannels() {
            return channels;
        }

        public void setChannels(List<Channel> channels) {
            this.channels = channels;
        }

        public List<Recipient> getRecipients() {
            return recipients;
        }

        public void setRecipients(List<Recipient> recipients) {
            this.recipients = recipients;
        }

        public Limits getLimits() {
            return limits;
        }

        public void setLimits(Limits limits) {
            this.limits = limits;
        }

        public Flags getFlags() {
            return flags;
        }

        public void setFlags(Flags flags) {
            this.flags = flags;
        }

        public Half getHalf() {
            return half;
        }

        public void setHalf(Half half) {
            this.half = half;
        }

        public List<Half> getHalves() {
            return halves;
        }

        public void setHalves(List<Half> halves) {
            this.halves = halves;
        }

        public Stamped getStamped() {
            return stamped;
        }

        public void setStamped(Stamped stamped) {
            this.stamped = stamped;
        }

        public Tally getTally() {
            return tally;
        }

        public void setTally(Tally tally) {
            this.tally = tally;
        }

        public com.fasterxml.jackson.databind.JsonNode getVaultTree() {
            return vaultTree;
        }

        public void setVaultTree(com.fasterxml.jackson.databind.JsonNode vaultTree) {
            this.vaultTree = vaultTree;
        }

        public com.fasterxml.jackson.databind.JsonNode getRemarks() {
            return remarks;
        }

        public void setRemarks(com.fasterxml.jackson.databind.JsonNode remarks) {
            this.remarks = remarks;
        }

        public Twin getTwin() {
            return twin;
        }

        public void setTwin(Twin twin) {
            this.twin = twin;
        }

        public Keyed getKeyed() {
            return keyed;
        }

        public void setKeyed(Keyed keyed) {
            this.keyed = keyed;
        }

        public Keyed getPinned() {
            return pinned;
        }

        public void setPinned(Keyed pinned) {
            this.pinned = pinned;
        }

        public String getCode() {
            return code;
        }

        public void setCode(String code) {
            this.code = code;
        }

        public Dsn getDsn() {
            return dsn;
        }

        public void setDsn(Dsn dsn) {
            this.dsn = dsn;
        }

        public Keyring getKeyring() {
            return keyring;
        }

        public void setKeyring(Keyring keyring) {
            this.keyring = keyring;
        }

        public Alias getAlias() {
            return alias;
        }

        public void setAlias(Alias alias) {
            this.alias = alias;
        }

        public Access getAccess() {
            return access;
        }

        public void setAccess(Access access) {
            this.access = access;
        }

        public Vault getVault() {
            return vault;
        }

        public void setVault(Vault vault) {
            this.vault = vault;
        }

        public String getRaw() {
            return raw;
        }

        public void setRaw(String raw) {
            this.raw = raw;
        }

        public Extras getExtras() {
            return extras;
        }

        public void setExtras(Extras extras) {
            this.extras = extras;
        }
    }

    @BeforeAll
    public static void startHibernate() {
        sessionFactory = new Configuration()
                .addAnnotatedClass(Plan.class)
                .addAnnotatedClass(Sketch.class)
                .setProperty("hibernate.connection.driver_class", "org.h2.Driver")
                .setProperty("hibernate.connection.url", "jdbc:h2:mem:audit-json;DB_CLOSE_DELAY=-1")
                .setProperty("hibernate.hbm2ddl.auto", "create-drop")
                .buildSessionFactory();
        DefaultListableBeanFactory beans = new DefaultListableBeanFactory();
        beans.registerSingleton("entityManagerFactory", sessionFactory);
        new HibernateAuditRegistrar(beans.getBeanProvider(EntityManagerFactory.class),
                new HibernateAuditChangeListener(new AuditDiff(new AuditMasking(List.of()))))
                .afterSingletonsInstantiated();
    }

    @AfterAll
    public static void stopHibernate() {
        if (sessionFactory != null) {
            sessionFactory.close();
        }
    }

    @BeforeEach
    public void seed() {
        RequestContextHolder.resetRequestAttributes();
        inTransaction(session -> {
            session.createMutationQuery("delete from Plan").executeUpdate();
            session.createMutationQuery("delete from Sketch").executeUpdate();
            session.persist(new Sketch(1L, "Rough"));

            Plan full = new Plan(1L, "Full");
            Schedule schedule = new Schedule("Daily", "AcuteCare");
            schedule.setToken("t-1");
            schedule.setUpdatedAt(new Date(1_000_000L));
            schedule.setWindow(new Window(1, 5));
            full.setSchedule(schedule);
            full.setSealed(new Window(2, 4));
            full.setChannels(new ArrayList<>(List.of(new Channel("Email", false), new Channel("Sms", false))));
            full.setRecipients(new ArrayList<>(List.of(new Recipient("Ada", "ada@example.com"))));
            full.setLimits(new Limits(1, 5));
            Flags flags = new Flags();
            flags.mode = "strict";
            full.setFlags(flags);
            full.setHalf(new Half("s-1", "u-1"));
            full.setHalves(new ArrayList<>(List.of(new Half("s-1", "u-1"), new Half("s-2", "u-2"))));
            full.setStamped(new Stamped(new Date(1_000_000L), "u-1"));
            full.setTally(new Tally(1));
            full.setAlias(new Alias("First"));
            full.setKeyring(new Keyring("hunter2"));
            full.setDsn(new Dsn("db-1", "Server=a;Pwd=one"));
            full.setKeyed(new Keyed(1, "k-old"));
            full.setPinned(new Keyed(1, "p-old"));
            full.setCode("abc");
            full.setTwin(new Twin("l-1", "o-1"));
            full.setVaultTree(tree("{\"note\":\"first\",\"password\":\"hunter2\"}"));
            full.setRemarks(tree("{\"note\":\"first\"}"));
            full.setAccess(new Access("ada", "s3cret"));
            full.setVault(new Vault("Main", "1234"));
            full.setRaw("{\"a\":1}");
            full.setExtras(new Extras("note", new Window(22, 6)));
            session.persist(full);

            session.persist(new Plan(2L, "Bare"));
        });
        request = new MockHttpServletRequest();
        RequestContextHolder.setRequestAttributes(new ServletRequestAttributes(request));
        AuditState.stored(request).captureChanges();
    }

    @AfterEach
    public void unbind() {
        RequestContextHolder.resetRequestAttributes();
    }

    private List<PropertyChange> captured() {
        return AuditState.from(request).changes();
    }

    /** Each change as {@code Entity.Property@row:old>new}, sorted, so a set of them reads at a glance. */
    private List<String> summary() {
        return captured().stream()
                .map(change -> change.entity() + "." + change.propertyName() + "@" + change.rowKey() + ":"
                        + change.initialPropertyValue() + ">" + change.newPropertyValue())
                .sorted().toList();
    }

    private PropertyChange single() {
        Assertions.assertEquals(1, captured().size(), () -> "expected one change but was " + summary());
        return captured().get(0);
    }

    private static void inTransaction(Consumer<Session> work) {
        try (Session session = sessionFactory.openSession()) {
            Transaction transaction = session.beginTransaction();
            try {
                work.accept(session);
                transaction.commit();
            } catch (RuntimeException e) {
                if (transaction.isActive()) {
                    transaction.rollback();
                }
                throw e;
            }
        }
    }

    @Test
    public void fieldOfAnObjectKeptAsJson_isReportedUnderTheObjectsClassAndTheOwningRow() {
        inTransaction(session -> session.find(Plan.class, 1L).getSchedule().setName("Nightly"));

        Assertions.assertEquals(List.of(new PropertyChange("Name", "Daily", "Nightly", "Schedule", "1")), captured());
    }

    @Test
    public void ownerAndObjectChangedInOneSave_areToldApartByTheEntity() {
        inTransaction(session -> {
            Plan plan = session.find(Plan.class, 1L);
            plan.setTitle("Renamed");
            plan.getSchedule().setName("Nightly");
        });

        Assertions.assertEquals(List.of("Plan.Title@1:Full>Renamed", "Schedule.Name@1:Daily>Nightly"), summary());
    }

    /** A row whose JSON columns were only loaded reports none of them, though no class here defines equals. */
    @Test
    public void objectsThatWereOnlyLoaded_areNotReported() {
        inTransaction(session -> session.find(Plan.class, 1L).setTitle("Renamed"));

        Assertions.assertEquals(List.of("Plan.Title@1:Full>Renamed"), summary());
    }

    @Test
    public void objectReplacedWithAnEqualOne_isNotReported() {
        inTransaction(session -> {
            Plan plan = session.find(Plan.class, 1L);
            Schedule same = new Schedule("Daily", "AcuteCare");
            same.setToken("t-1");
            same.setUpdatedAt(new Date(1_000_000L));
            same.setWindow(new Window(1, 5));
            plan.setSchedule(same);
            plan.setTitle("Renamed");
        });

        Assertions.assertEquals(List.of("Plan.Title@1:Full>Renamed"), summary());
    }

    @Test
    public void objectSetForTheFirstTime_readsEachFieldFromEmpty() {
        inTransaction(session -> session.find(Plan.class, 2L).setSchedule(new Schedule("New", "A", "B")));

        Assertions.assertEquals(List.of("Schedule.Daily@2:>[\"A\",\"B\"]", "Schedule.Name@2:>New"), summary());
    }

    @Test
    public void objectCleared_readsEachFieldAsEmpty() {
        inTransaction(session -> session.find(Plan.class, 1L).setSchedule(null));

        Assertions.assertEquals(
                List.of("Schedule.Daily@1:[\"AcuteCare\"]>",
                        "Schedule.Name@1:Daily>",
                        "Schedule.Token@1:" + AuditMasking.REDACTED + ">" + AuditMasking.REDACTED,
                        "Window.EndHour@1:5>",
                        "Window.StartHour@1:1>"),
                summary());
    }

    @Test
    public void maskedFieldOfAnObject_isReportedAsChangedButNotShown() {
        inTransaction(session -> session.find(Plan.class, 1L).getSchedule().setToken("t-2"));

        Assertions.assertEquals(
                List.of(new PropertyChange("Token", AuditMasking.REDACTED, AuditMasking.REDACTED, "Schedule", "1")),
                captured());
    }

    @Test
    public void columnMaskedAsAWhole_masksEveryFieldInside() {
        inTransaction(session -> session.find(Plan.class, 1L).getSealed().setEndHour(9));

        Assertions.assertEquals(
                List.of(new PropertyChange("EndHour", AuditMasking.REDACTED, AuditMasking.REDACTED, "Window", "1")),
                captured());
    }

    @Test
    public void timestampOfAnObject_isNotReported() {
        inTransaction(session -> {
            Schedule schedule = session.find(Plan.class, 1L).getSchedule();
            schedule.setUpdatedAt(new Date(2_000_000L));
            schedule.setName("Nightly");
        });

        Assertions.assertEquals(List.of("Schedule.Name@1:Daily>Nightly"), summary());
    }

    /** The JSON differs, but only by a value that is never reported, so the column is not reported whole either. */
    @Test
    public void timestampAloneChanging_reportsNothing() {
        inTransaction(session -> session.find(Plan.class, 1L).getSchedule().setUpdatedAt(new Date(2_000_000L)));

        inTransaction(session -> Assertions.assertEquals(new Date(2_000_000L),
                session.find(Plan.class, 1L).getSchedule().getUpdatedAt(), "the database stored the new timestamp"));
        Assertions.assertEquals(List.of(), summary());
    }

    @Test
    public void objectInsideAnObject_isReportedUnderItsOwnClass() {
        inTransaction(session -> session.find(Plan.class, 1L).getSchedule().getWindow().setEndHour(7));

        Assertions.assertEquals(List.of(new PropertyChange("EndHour", "5", "7", "Window", "1")), captured());
    }

    /** Tenant's shape in .NET: a schedule owned by a facility, holding lists of report names. */
    @Test
    public void listOfSimpleValuesInsideAnObject_isReportedAsAJsonArray() {
        inTransaction(session ->
                session.find(Plan.class, 1L).getSchedule().setDaily(new String[] {"AcuteCare", "HSLOC"}));

        Assertions.assertEquals(
                List.of(new PropertyChange("Daily", "[\"AcuteCare\"]", "[\"AcuteCare\",\"HSLOC\"]", "Schedule", "1")),
                captured());
    }

    /** Notification's shape in .NET: the row key is the owner's with the item's position, counted from one. */
    @Test
    public void fieldOfAnItemInAListOfObjects_isReportedUnderTheItemsClassAndPosition() {
        inTransaction(session -> session.find(Plan.class, 1L).getChannels().get(1).setEnabled(true));

        Assertions.assertEquals(List.of(new PropertyChange("Enabled", "false", "true", "Channel", "1|2")), captured());
    }

    @Test
    public void maskedFieldOfAnItem_isReportedAsChangedButNotShown() {
        inTransaction(session -> session.find(Plan.class, 1L).getRecipients().get(0).setEmail("grace@example.com"));

        Assertions.assertEquals(
                List.of(new PropertyChange("Email", AuditMasking.REDACTED, AuditMasking.REDACTED, "Recipient", "1|1")),
                captured());
    }

    /** Read by position, an added item would not show at all, so the list is reported as one value. */
    @Test
    public void itemAddedToAListOfObjects_isReportedAsTheWholeList() {
        inTransaction(session -> session.find(Plan.class, 1L).getChannels().add(new Channel("Pager", true)));

        PropertyChange change = single();
        Assertions.assertEquals("Channels", change.propertyName());
        Assertions.assertEquals("Plan", change.entity());
        Assertions.assertEquals("1", change.rowKey());
        Assertions.assertFalse(change.initialPropertyValue().contains("Pager"), change.initialPropertyValue());
        Assertions.assertTrue(change.newPropertyValue().contains("Pager"), change.newPropertyValue());
        Assertions.assertTrue(change.newPropertyValue().startsWith("[{"), change.newPropertyValue());
    }

    @Test
    public void itemRemovedFromAListOfObjects_isReportedAsTheWholeList() {
        inTransaction(session -> session.find(Plan.class, 1L).getChannels().remove(0));

        PropertyChange change = single();
        Assertions.assertEquals("Channels", change.propertyName());
        Assertions.assertTrue(change.initialPropertyValue().contains("Email"), change.initialPropertyValue());
        Assertions.assertFalse(change.newPropertyValue().contains("Email"), change.newPropertyValue());
    }

    /** One value would show the address that is masked on every other save, so the whole list is masked. */
    @Test
    public void itemAddedToAListWhoseItemsHaveAMaskedField_isMaskedWhole() {
        inTransaction(session ->
                session.find(Plan.class, 1L).getRecipients().add(new Recipient("Grace", "grace@example.com")));

        Assertions.assertEquals(
                List.of(new PropertyChange("Recipients", AuditMasking.REDACTED, AuditMasking.REDACTED, "Plan", "1")),
                captured());
    }

    @Test
    public void record_isReportedAsOneValue() {
        inTransaction(session -> session.find(Plan.class, 1L).setLimits(new Limits(1, 9)));

        PropertyChange change = single();
        Assertions.assertEquals("Limits", change.propertyName());
        Assertions.assertEquals("Plan", change.entity());
        Assertions.assertTrue(change.initialPropertyValue().contains("5"), change.initialPropertyValue());
        Assertions.assertTrue(change.newPropertyValue().contains("9"), change.newPropertyValue());
    }

    @Test
    public void classWithPublicFieldsAndNoGetters_isReportedAsOneValue() {
        inTransaction(session -> session.find(Plan.class, 1L).getFlags().mode = "lax");

        PropertyChange change = single();
        Assertions.assertEquals("Flags", change.propertyName());
        Assertions.assertEquals("Plan", change.entity());
        Assertions.assertTrue(change.newPropertyValue().contains("lax"), change.newPropertyValue());
    }

    /** A change no getter shows is still a change: the JSON differs, so the column is reported as one value. */
    @Test
    public void fieldWithNoGetterChangingAlone_isReportedAsOneValue() {
        inTransaction(session -> session.find(Plan.class, 1L).getHalf().changeUnseen("u-2"));

        PropertyChange change = single();
        Assertions.assertEquals("Half", change.propertyName());
        Assertions.assertEquals("Plan", change.entity());
        Assertions.assertTrue(change.newPropertyValue().contains("u-2"), change.newPropertyValue());
    }

    /**
     * A field with a getter changing in the same save must not hide the one without: the column is reported as
     * one value, which shows both, and the field with the getter is not reported beside it.
     */
    @Test
    public void fieldWithNoGetterChangingBesideOneWithAGetter_isReportedAsOneValue() {
        inTransaction(session -> {
            Half half = session.find(Plan.class, 1L).getHalf();
            half.setSeen("s-2");
            half.changeUnseen("u-2");
        });

        PropertyChange change = single();
        Assertions.assertEquals("Half", change.propertyName());
        Assertions.assertEquals("Plan", change.entity());
        Assertions.assertEquals("1", change.rowKey());
        String before = change.initialPropertyValue();
        String after = change.newPropertyValue();
        Assertions.assertTrue(before.contains("s-1") && before.contains("u-1"), before);
        Assertions.assertTrue(after.contains("s-2") && after.contains("u-2"), after);
    }

    /**
     * A timestamp's change is not reported on its own, and the field with no getter that changed beside it
     * still is: as the column's one value, which is everything stored in the column, the timestamp with it.
     */
    @Test
    public void fieldWithNoGetterChangingBesideATimestamp_isReportedAsOneValue() {
        inTransaction(session -> {
            Stamped stamped = session.find(Plan.class, 1L).getStamped();
            stamped.setUpdatedAt(new Date(2_000_000L));
            stamped.changeUnseen("u-2");
        });

        PropertyChange change = single();
        Assertions.assertEquals("Stamped", change.propertyName());
        Assertions.assertEquals("Plan", change.entity());
        Assertions.assertTrue(change.newPropertyValue().contains("u-2"), change.newPropertyValue());
    }

    /** Inside an item of a list as well: the list is reported as one value, which shows the item whole. */
    @Test
    public void fieldWithNoGetterChangingInAnItemOfAList_isReportedAsTheWholeList() {
        inTransaction(session -> {
            Half item = session.find(Plan.class, 1L).getHalves().get(1);
            item.setSeen("s-9");
            item.changeUnseen("u-9");
        });

        PropertyChange change = single();
        Assertions.assertEquals("Halves", change.propertyName());
        Assertions.assertEquals("Plan", change.entity());
        Assertions.assertEquals("1", change.rowKey());
        String after = change.newPropertyValue();
        Assertions.assertTrue(after.contains("s-9") && after.contains("u-9"), after);
    }

    /** What is not written to the JSON is no change to it: the field with the getter is reported on its own. */
    @Test
    public void fieldThatIsNotStoredChangingBesideOneWithAGetter_leavesTheReportFieldByField() {
        inTransaction(session -> {
            Tally tally = session.find(Plan.class, 1L).getTally();
            tally.setCount(2);
            tally.scribble("working");
        });

        Assertions.assertEquals(List.of(new PropertyChange("Count", "1", "2", "Tally", "1")), captured());
    }

    /**
     * A getter is matched to what is stored by name. One stored under another name cannot be matched, so its
     * change is reported as the column's one value: coarser, but nothing that changed is left out.
     */
    @Test
    public void propertyStoredUnderAnotherNameThanItsGetters_isReportedAsOneValue() {
        inTransaction(session -> session.find(Plan.class, 1L).getAlias().setLabel("Second"));

        PropertyChange change = single();
        Assertions.assertEquals("Alias", change.propertyName());
        Assertions.assertEquals("Plan", change.entity());
        Assertions.assertTrue(change.initialPropertyValue().contains("First"), change.initialPropertyValue());
        Assertions.assertTrue(change.newPropertyValue().contains("Second"), change.newPropertyValue());
    }

    private static com.fasterxml.jackson.databind.JsonNode tree(String json) {
        try {
            return new com.fasterxml.jackson.databind.ObjectMapper().readTree(json);
        } catch (com.fasterxml.jackson.core.JsonProcessingException e) {
            throw new IllegalStateException(e);
        }
    }

    /** A JSON tree is shown as one value, so a secret-like name in it masks the column whole. */
    @Test
    public void jsonTreeHoldingASecretLikeName_isMaskedWhole() {
        inTransaction(session -> session.find(Plan.class, 1L)
                .setVaultTree(tree("{\"note\":\"first\",\"password\":\"correct-horse\"}")));

        Assertions.assertEquals(List.of(
                new PropertyChange("VaultTree", AuditMasking.REDACTED, AuditMasking.REDACTED, "Plan", "1")), captured());
    }

    @Test
    public void jsonTreeHoldingNoSecretLikeName_isReportedAsOneValue() {
        inTransaction(session -> session.find(Plan.class, 1L).setRemarks(tree("{\"note\":\"second\"}")));

        PropertyChange change = single();
        Assertions.assertEquals("Remarks", change.propertyName());
        Assertions.assertTrue(change.initialPropertyValue().contains("first"), change.initialPropertyValue());
        Assertions.assertTrue(change.newPropertyValue().contains("second"), change.newPropertyValue());
    }

    /**
     * The field with no getter is stored under a name that reads as the getter's, so the getter's change must
     * not pass for both: the column is reported as one value, which shows the two.
     */
    @Test
    public void fieldWithNoGetterStoredUnderANameThatReadsAsAGetters_isReportedAsOneValue() {
        inTransaction(session -> {
            Twin twin = session.find(Plan.class, 1L).getTwin();
            twin.setLabel("l-2");
            twin.label_ = "o-2";
        });

        PropertyChange change = single();
        Assertions.assertEquals("Twin", change.propertyName());
        Assertions.assertEquals("Plan", change.entity());
        String before = change.initialPropertyValue();
        String after = change.newPropertyValue();
        Assertions.assertTrue(before.contains("l-1") && before.contains("o-1"), before);
        Assertions.assertTrue(after.contains("l-2") && after.contains("o-2"), after);
    }

    /**
     * The object says it is equal to what it was, since its key is the same, and Hibernate believes it. Another
     * column makes the row dirty, though, and the update writes every column, this one's new label included:
     * the change is in the database, so it is reported.
     */
    @Test
    public void jsonObjectThatCallsItselfEqualThoughAFieldChanged_isStillReported() {
        inTransaction(session -> {
            Plan plan = session.find(Plan.class, 1L);
            plan.setKeyed(new Keyed(1, "k-new"));
            plan.setTitle("Renamed");
        });

        Assertions.assertEquals(
                List.of("Keyed.Label@1:k-old>k-new", "Plan.Title@1:Full>Renamed"), summary());
        inTransaction(session -> Assertions.assertEquals(
                "k-new", session.find(Plan.class, 1L).getKeyed().getLabel(), "the database stored the new label"));
    }

    /**
     * A row that writes only the columns Hibernate found changed does not write this one: the object says it is
     * equal to what it was, and Hibernate believes it. The database kept the old label, so nothing is reported
     * for it, though the JSON of the two objects differs.
     */
    @Test
    public void jsonObjectThatCallsItselfEqual_onARowThatWritesOnlyWhatChanged_isNotReported() {
        inTransaction(session -> {
            Sketch sketch = session.find(Sketch.class, 1L);
            sketch.setKeyed(new Keyed(1, "k-new"));
            sketch.setTitle("Renamed");
        });

        inTransaction(session -> Assertions.assertEquals(
                "k-old", session.find(Sketch.class, 1L).getKeyed().getLabel(), "the database kept the old label"));
        Assertions.assertEquals(List.of("Sketch.Title@1:Rough>Renamed"), summary());
    }

    /**
     * The same through a converter. The object says it is equal to what it was, and the update writes the
     * column all the same, new label included: what the converter stores is what says whether it changed.
     * The value is one text holding the object's {@code key}, a name that is masked, so it is masked whole;
     * that the change is reported at all is what is checked.
     */
    @Test
    public void convertedObjectThatCallsItselfEqualThoughAFieldChanged_isStillReported() {
        inTransaction(session -> {
            Plan plan = session.find(Plan.class, 1L);
            plan.setPinned(new Keyed(1, "p-new"));
            plan.setTitle("Renamed");
        });

        inTransaction(session -> Assertions.assertEquals(
                "p-new", session.find(Plan.class, 1L).getPinned().getLabel(), "the database stored the new label"));
        Assertions.assertEquals(
                List.of("Plan.Pinned@1:[redacted]>[redacted]", "Plan.Title@1:Full>Renamed"), summary());
    }

    /**
     * The two values differ and the converter stores them as one, so the database holds what it held: nothing
     * changed there, and the two values as the object has them are not reported in its place.
     */
    @Test
    public void convertedValueStoredAsItWasThoughTheValueDiffers_isNotReported() {
        inTransaction(session -> {
            Plan plan = session.find(Plan.class, 1L);
            plan.setCode("ABC");
            plan.setTitle("Renamed");
        });

        Assertions.assertEquals(List.of("Plan.Title@1:Full>Renamed"), summary());
    }

    /** And on a row that writes only what changed, the converted column is not written, so it is not reported. */
    @Test
    public void convertedObjectThatCallsItselfEqual_onARowThatWritesOnlyWhatChanged_isNotReported() {
        inTransaction(session -> {
            Sketch sketch = session.find(Sketch.class, 1L);
            sketch.setPinned(new Keyed(1, "p-new"));
            sketch.setTitle("Renamed");
        });

        inTransaction(session -> Assertions.assertEquals(
                "p-old", session.find(Sketch.class, 1L).getPinned().getLabel(), "the database kept the old label"));
        Assertions.assertEquals(List.of("Sketch.Title@1:Rough>Renamed"), summary());
    }

    /**
     * The member is {@code connection_string} and is stored as {@code connectionString}: one name, written two
     * ways. It is read field by field, so the mask must hold for the name as the member writes it.
     */
    @Test
    public void propertyWhoseNameIsMaskedUnderOtherSeparators_isMaskedFieldByField() {
        inTransaction(session -> {
            Dsn dsn = session.find(Plan.class, 1L).getDsn();
            dsn.setHost("db-2");
            dsn.setConnection_string("Server=a;Pwd=two");
        });

        Assertions.assertEquals(List.of(
                "Dsn.Connection_string@1:[redacted]>[redacted]", "Dsn.Host@1:db-1>db-2"), summary());
    }

    /**
     * The member is called {@code value}, which masks nothing, and is stored as {@code password}. The column
     * is shown as it is stored, so the stored name is what must be looked at.
     */
    @Test
    public void propertyStoredUnderASecretLikeName_isMaskedWhole() {
        inTransaction(session -> session.find(Plan.class, 1L).getKeyring().setValue("correct-horse"));

        Assertions.assertEquals(List.of(
                new PropertyChange("Keyring", AuditMasking.REDACTED, AuditMasking.REDACTED, "Plan", "1")), captured());
    }

    /** A record is shown as one value, which would show the component that is masked. */
    @Test
    public void recordWithAMaskedComponent_isMaskedWhole() {
        inTransaction(session -> session.find(Plan.class, 1L).setAccess(new Access("grace", "s3cret")));

        Assertions.assertEquals(
                List.of(new PropertyChange("Access", AuditMasking.REDACTED, AuditMasking.REDACTED, "Plan", "1")),
                captured());
    }

    /** The same when a field with a getter changed beside it: one masked value, and no row for the other. */
    @Test
    public void maskedFieldWithNoGetterChangingBesideOneWithAGetter_isMaskedWhole() {
        inTransaction(session -> {
            Vault vault = session.find(Plan.class, 1L).getVault();
            vault.setLabel("Spare");
            vault.changePin("9999");
        });

        Assertions.assertEquals(
                List.of(new PropertyChange("Vault", AuditMasking.REDACTED, AuditMasking.REDACTED, "Plan", "1")),
                captured());
    }

    /**
     * A masked field with no getter cannot be matched to the getter that may show it, so the fields beside it
     * are masked too: the change is reported, its values are not.
     */
    @Test
    public void fieldBesideAMaskedFieldWithNoGetter_isReportedAsChangedButNotShown() {
        inTransaction(session -> session.find(Plan.class, 1L).getVault().setLabel("Spare"));

        Assertions.assertEquals(List.of(
                new PropertyChange("Label", AuditMasking.REDACTED, AuditMasking.REDACTED, "Vault", "1")), captured());
    }

    /** The one value an unseen change falls back to would show the masked field, getter or no getter. */
    @Test
    public void maskedFieldWithNoGetterChangingAlone_isMaskedWhole() {
        inTransaction(session -> session.find(Plan.class, 1L).getVault().changePin("9999"));

        Assertions.assertEquals(
                List.of(new PropertyChange("Vault", AuditMasking.REDACTED, AuditMasking.REDACTED, "Plan", "1")),
                captured());
    }

    @Test
    public void textKeptInAJsonColumn_isReportedOnceAsItIs() {
        inTransaction(session -> session.find(Plan.class, 1L).setRaw("{\"a\":2}"));

        Assertions.assertEquals(
                List.of(new PropertyChange("Raw", "{\"a\":1}", "{\"a\":2}", "Plan", "1")), captured());
    }

    @Test
    public void objectKeptAsJsonInsideAnEmbeddedObject_isReportedFieldByField() {
        inTransaction(session -> session.find(Plan.class, 1L).getExtras().getQuietHours().setStartHour(23));

        Assertions.assertEquals(List.of(new PropertyChange("StartHour", "22", "23", "Window", "1")), captured());
    }
}
