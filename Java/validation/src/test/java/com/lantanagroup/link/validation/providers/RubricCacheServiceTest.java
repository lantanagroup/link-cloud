package com.lantanagroup.link.validation.providers;

import com.fasterxml.jackson.annotation.JsonAutoDetect;
import com.fasterxml.jackson.annotation.PropertyAccessor;
import com.fasterxml.jackson.databind.DeserializationFeature;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.fasterxml.jackson.databind.jsontype.impl.LaissezFaireSubTypeValidator;
import com.fasterxml.jackson.datatype.jsr310.JavaTimeModule;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.models.RubricVersionSnapshot;
import com.lantanagroup.link.validation.repositories.RubricCheckRepository;
import com.lantanagroup.link.validation.repositories.RubricVersionRepository;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.springframework.cache.CacheManager;
import org.springframework.cache.annotation.EnableCaching;
import org.springframework.cache.concurrent.ConcurrentMapCacheManager;
import org.springframework.context.annotation.AnnotationConfigApplicationContext;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Configuration;
import org.springframework.transaction.support.TransactionSynchronization;
import org.springframework.transaction.support.TransactionSynchronizationManager;
import org.springframework.transaction.support.TransactionSynchronizationUtils;

import java.time.OffsetDateTime;
import java.util.List;
import java.util.Optional;

import static org.assertj.core.api.Assertions.assertThat;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.never;
import static org.mockito.Mockito.times;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.when;

class RubricCacheServiceTest {

    private static final Long VERSION_ID = 1L;

    private AnnotationConfigApplicationContext context;
    private RubricCacheService cacheService;
    private RubricVersionRepository versionRepository;
    private RubricCheckRepository checkRepository;

    @Configuration
    @EnableCaching
    static class CacheTestConfig {
        @Bean
        CacheManager cacheManager() {
            return new ConcurrentMapCacheManager(RubricCacheService.VERSION_CACHE, RubricCacheService.LATEST_SEMVER_CACHE);
        }

        @Bean
        RubricVersionRepository rubricVersionRepository() {
            return mock(RubricVersionRepository.class);
        }

        @Bean
        RubricCheckRepository rubricCheckRepository() {
            return mock(RubricCheckRepository.class);
        }

        @Bean
        RubricCacheService rubricCacheService(RubricVersionRepository versionRepository,
                                              RubricCheckRepository checkRepository,
                                              CacheManager cacheManager) {
            return new RubricCacheService(versionRepository, checkRepository, cacheManager);
        }
    }

    @BeforeEach
    void setUp() {
        context = new AnnotationConfigApplicationContext(CacheTestConfig.class);
        cacheService = context.getBean(RubricCacheService.class);
        versionRepository = context.getBean(RubricVersionRepository.class);
        checkRepository = context.getBean(RubricCheckRepository.class);
    }

    @AfterEach
    void tearDown() {
        context.close();
    }

    private static RubricVersion version(RubricVersionStatus status) {
        return RubricVersion.builder()
                .rubricVersionId(VERSION_ID)
                .rubricId("piqi.core")
                .semver("1.0.0")
                .status(status)
                .checksum("abc")
                .build();
    }

    private static RubricCheck check() {
        return RubricCheck.builder()
                .checkId(100L)
                .rubricVersionId(VERSION_ID)
                .checkLocalId("c1")
                .type(CheckType.FHIRPATH)
                .dimension(PiqiDimension.CONFORMANCE)
                .parametersJson("{\"expr\":\"name.exists()\"}")
                .severityOverride(Severity.WARNING)
                .ordinal(1)
                .enabled(true)
                .build();
    }

    private void stubDb() {
        when(versionRepository.findByRubricIdAndSemverAndDeletedFalse("piqi.core", "1.0.0"))
                .thenReturn(Optional.of(version(RubricVersionStatus.PUBLISHED)));
        when(checkRepository.findByRubricVersionIdAndDeletedFalseOrderByOrdinalAsc(VERSION_ID))
                .thenReturn(List.of(check()));
        when(versionRepository.findByRubricIdAndStatusAndDeletedFalse("piqi.core", RubricVersionStatus.PUBLISHED))
                .thenReturn(List.of(version(RubricVersionStatus.PUBLISHED)));
    }

    @Test
    @DisplayName("first get hits the DB and caches; the second identical get is served from the cache")
    void firstGetFromDbSecondFromCache() {
        stubDb();

        RubricVersionSnapshot first = cacheService.getVersion("piqi.core", "1.0.0");
        RubricVersionSnapshot second = cacheService.getVersion("piqi.core", "1.0.0");

        assertThat(first).isNotNull();
        assertThat(second).isEqualTo(first);
        verify(versionRepository, times(1)).findByRubricIdAndSemverAndDeletedFalse("piqi.core", "1.0.0");
        verify(checkRepository, times(1)).findByRubricVersionIdAndDeletedFalseOrderByOrdinalAsc(VERSION_ID);
    }

    @Test
    @DisplayName("leading-zero and canonical semver share one cache entry and one canonical DB lookup")
    void getVersion_normalizesKeyAndLookup() {
        stubDb(); // stubs findByRubricIdAndSemver("piqi.core", "1.0.0")

        RubricVersionSnapshot viaLeadingZero = cacheService.getVersion("piqi.core", "01.0.0");
        RubricVersionSnapshot viaCanonical = cacheService.getVersion("piqi.core", "1.0.0");

        assertThat(viaLeadingZero).isNotNull();
        assertThat(viaCanonical).isEqualTo(viaLeadingZero);
        // one DB hit total: the canonical lookup, whose result serves both cache keys;
        // the raw "01.0.0" must never reach the repository
        verify(versionRepository, times(1)).findByRubricIdAndSemverAndDeletedFalse("piqi.core", "1.0.0");
        verify(versionRepository, never()).findByRubricIdAndSemverAndDeletedFalse("piqi.core", "01.0.0");
    }

    @Test
    @DisplayName("evictVersion normalizes its key, so evicting '01.0.0' clears the entry cached as '1.0.0'")
    void evictVersion_normalizesKey() {
        stubDb();
        cacheService.getVersion("piqi.core", "1.0.0"); // cached under piqi.core:1.0.0

        cacheService.evictVersion("piqi.core", "01.0.0"); // non-canonical arg must still clear it
        cacheService.getVersion("piqi.core", "1.0.0");    // cache miss -> a second DB hit

        verify(versionRepository, times(2)).findByRubricIdAndSemverAndDeletedFalse("piqi.core", "1.0.0");
    }

    @Test
    @DisplayName("evictVersion removes the semver entry AND the latest pointer, so both re-query the DB")
    void evictVersionClearsBothCaches() {
        stubDb();
        cacheService.getVersion("piqi.core", "1.0.0");
        cacheService.getLatestPublishedSemver("piqi.core");

        cacheService.evictVersion("piqi.core", "1.0.0");
        cacheService.getVersion("piqi.core", "1.0.0");
        cacheService.getLatestPublishedSemver("piqi.core");

        verify(versionRepository, times(2)).findByRubricIdAndSemverAndDeletedFalse("piqi.core", "1.0.0");
        verify(versionRepository, times(2)).findByRubricIdAndStatusAndDeletedFalse("piqi.core", RubricVersionStatus.PUBLISHED);
    }

    @Test
    @DisplayName("inside a transaction, evictVersion waits for the commit, so a read before it cannot re-cache the old row for good")
    void evictVersionInTransactionWaitsForCommit() {
        stubDb();
        cacheService.getVersion("piqi.core", "1.0.0");
        cacheService.getLatestPublishedSemver("piqi.core");

        TransactionSynchronizationManager.initSynchronization();
        try {
            cacheService.evictVersion("piqi.core", "1.0.0");

            // not yet committed: both entries are still cached, and a read in between is served from them
            assertThat(cached(RubricCacheService.VERSION_CACHE, "piqi.core:1.0.0")).isTrue();
            assertThat(cached(RubricCacheService.LATEST_SEMVER_CACHE, "piqi.core")).isTrue();
            cacheService.getVersion("piqi.core", "1.0.0");
            verify(versionRepository, times(1)).findByRubricIdAndSemverAndDeletedFalse("piqi.core", "1.0.0");

            List<TransactionSynchronization> synchronizations = TransactionSynchronizationManager.getSynchronizations();
            TransactionSynchronizationUtils.invokeAfterCommit(synchronizations);
        } finally {
            TransactionSynchronizationManager.clearSynchronization();
        }

        // committed: both are gone, and the next read goes to the database
        assertThat(cached(RubricCacheService.VERSION_CACHE, "piqi.core:1.0.0")).isFalse();
        assertThat(cached(RubricCacheService.LATEST_SEMVER_CACHE, "piqi.core")).isFalse();
        cacheService.getVersion("piqi.core", "1.0.0");
        verify(versionRepository, times(2)).findByRubricIdAndSemverAndDeletedFalse("piqi.core", "1.0.0");
    }

    @Test
    @DisplayName("a transaction that rolls back leaves the cache as it was, since the row did not change")
    void evictVersionInRolledBackTransactionEvictsNothing() {
        stubDb();
        cacheService.getVersion("piqi.core", "1.0.0");

        TransactionSynchronizationManager.initSynchronization();
        try {
            cacheService.evictVersion("piqi.core", "1.0.0");
            TransactionSynchronizationUtils.invokeAfterCompletion(
                    TransactionSynchronizationManager.getSynchronizations(), TransactionSynchronization.STATUS_ROLLED_BACK);
        } finally {
            TransactionSynchronizationManager.clearSynchronization();
        }

        assertThat(cached(RubricCacheService.VERSION_CACHE, "piqi.core:1.0.0")).isTrue();
    }

    private boolean cached(String cacheName, Object key) {
        return context.getBean(CacheManager.class).getCache(cacheName).get(key) != null;
    }

    @Test
    @DisplayName("latest published semver is cached and is the most recently published (by publishedAt), not the highest semver")
    void latestPublishedSemverCachedAndByPublishDate() {
        // 1.9.0 was published AFTER 1.10.0 — e.g. a hotfix issued once 1.10.0 was rolled back — so
        // "latest" must be 1.9.0. This proves the pointer follows publishedAt, not semantic version
        // order, and guards the behaviour getLatestPublishedSemver now implements.
        when(versionRepository.findByRubricIdAndStatusAndDeletedFalse("piqi.core", RubricVersionStatus.PUBLISHED))
                .thenReturn(List.of(
                        RubricVersion.builder().rubricId("piqi.core").semver("1.10.0")
                                .status(RubricVersionStatus.PUBLISHED).checksum("x")
                                .publishedAt(OffsetDateTime.parse("2026-01-01T00:00:00Z")).build(),
                        RubricVersion.builder().rubricId("piqi.core").semver("1.9.0")
                                .status(RubricVersionStatus.PUBLISHED).checksum("x")
                                .publishedAt(OffsetDateTime.parse("2026-02-01T00:00:00Z")).build()));

        assertThat(cacheService.getLatestPublishedSemver("piqi.core")).isEqualTo("1.9.0");
        assertThat(cacheService.getLatestPublishedSemver("piqi.core")).isEqualTo("1.9.0");
        verify(versionRepository, times(1)).findByRubricIdAndStatusAndDeletedFalse("piqi.core", RubricVersionStatus.PUBLISHED);
    }

    @Test
    @DisplayName("a row with no publishedAt is treated as oldest rather than throwing")
    void latestPublishedSemverToleratesMissingPublishedAt() {
        // A real PUBLISHED row always has publishedAt set, but a stale/hand-built row might not.
        // nullsFirst treats the missing value as oldest, so it never wins and never NPEs.
        when(versionRepository.findByRubricIdAndStatusAndDeletedFalse("piqi.core", RubricVersionStatus.PUBLISHED))
                .thenReturn(List.of(
                        RubricVersion.builder().rubricId("piqi.core").semver("1.0.0")
                                .status(RubricVersionStatus.PUBLISHED).checksum("x").build(),
                        RubricVersion.builder().rubricId("piqi.core").semver("2.0.0")
                                .status(RubricVersionStatus.PUBLISHED).checksum("x")
                                .publishedAt(OffsetDateTime.parse("2026-01-01T00:00:00Z")).build()));

        assertThat(cacheService.getLatestPublishedSemver("piqi.core")).isEqualTo("2.0.0");
    }

    @Test
    @DisplayName("not-found results are never cached, so a version registered after a miss is visible immediately")
    void nullResultsAreNotCached() {
        when(versionRepository.findByRubricIdAndSemverAndDeletedFalse("piqi.core", "1.0.0")).thenReturn(Optional.empty());

        assertThat(cacheService.getVersion("piqi.core", "1.0.0")).isNull();

        stubDb();
        assertThat(cacheService.getVersion("piqi.core", "1.0.0")).isNotNull();
        verify(versionRepository, times(2)).findByRubricIdAndSemverAndDeletedFalse("piqi.core", "1.0.0");
    }

    @Test
    @DisplayName("snapshot mapping round-trips all scalar fields of the version and its checks")
    void snapshotMappingRoundTrip() {
        RubricVersion v = version(RubricVersionStatus.PUBLISHED);
        RubricCheck c = check();

        RubricVersionSnapshot snapshot = RubricVersionSnapshot.from(v, List.of(c));
        RubricVersion mappedVersion = snapshot.toVersionEntity();
        RubricCheck mappedCheck = snapshot.toCheckEntities().get(0);

        assertThat(mappedVersion.getRubricVersionId()).isEqualTo(v.getRubricVersionId());
        assertThat(mappedVersion.getRubricId()).isEqualTo(v.getRubricId());
        assertThat(mappedVersion.getSemver()).isEqualTo(v.getSemver());
        assertThat(mappedVersion.getStatus()).isEqualTo(v.getStatus());
        assertThat(mappedVersion.getChecksum()).isEqualTo(v.getChecksum());

        assertThat(mappedCheck.getCheckId()).isEqualTo(c.getCheckId());
        assertThat(mappedCheck.getRubricVersionId()).isEqualTo(c.getRubricVersionId());
        assertThat(mappedCheck.getCheckLocalId()).isEqualTo(c.getCheckLocalId());
        assertThat(mappedCheck.getType()).isEqualTo(c.getType());
        assertThat(mappedCheck.getDimension()).isEqualTo(c.getDimension());
        assertThat(mappedCheck.getParametersJson()).isEqualTo(c.getParametersJson());
        assertThat(mappedCheck.getSeverityOverride()).isEqualTo(c.getSeverityOverride());
        assertThat(mappedCheck.getOrdinal()).isEqualTo(c.getOrdinal());
        assertThat(mappedCheck.isEnabled()).isEqualTo(c.isEnabled());
    }

    @Test
    @DisplayName("snapshot survives a Redis-style serialization round-trip (NON_FINAL default typing)")
    void snapshotSurvivesRedisSerialization() throws Exception {
        // mirror of RedisCacheConfig.redisCacheConfiguration()'s ObjectMapper: if the snapshot
        // ever becomes a record/final class, this deserializes as LinkedHashMap and fails here
        // instead of at runtime in Redis mode
        ObjectMapper redisStyleMapper = new ObjectMapper()
                .registerModule(new JavaTimeModule())
                .activateDefaultTypingAsProperty(
                        LaissezFaireSubTypeValidator.instance,
                        ObjectMapper.DefaultTyping.NON_FINAL,
                        "@class")
                .setVisibility(PropertyAccessor.ALL, JsonAutoDetect.Visibility.ANY)
                .configure(DeserializationFeature.FAIL_ON_UNKNOWN_PROPERTIES, false);

        RubricVersionSnapshot original =
                RubricVersionSnapshot.from(version(RubricVersionStatus.PUBLISHED), List.of(check()));

        String json = redisStyleMapper.writeValueAsString(original);
        Object roundTripped = redisStyleMapper.readValue(json, Object.class);

        assertThat(roundTripped).isInstanceOf(RubricVersionSnapshot.class);
        assertThat(roundTripped).isEqualTo(original);

        // the latest-pointer cache stores a plain String — it must round-trip as a String too
        Object semver = redisStyleMapper.readValue(redisStyleMapper.writeValueAsString("1.10.0"), Object.class);
        assertThat(semver).isEqualTo("1.10.0");
    }
}
