package com.lantanagroup.link.validation.services;

import com.github.benmanes.caffeine.cache.Cache;
import com.github.benmanes.caffeine.cache.Caffeine;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.exceptions.RubricLifecycleException;
import com.lantanagroup.link.validation.exceptions.RubricVersionNotFoundException;
import com.lantanagroup.link.validation.models.RubricVersionSnapshot;
import com.lantanagroup.link.validation.models.Semver;
import com.lantanagroup.link.validation.providers.RubricCacheService;
import lombok.RequiredArgsConstructor;
import org.springframework.stereotype.Service;

import java.time.Duration;
import java.util.List;

@Service
@RequiredArgsConstructor
public class RubricVersionResolver {

    private final RubricCacheService cacheService;

    // The versions evaluated lately, so reading their checks after an evaluation needs no second trip to the shared
    // cache. Only versions that were PUBLISHED, whose checks can never change again; the status can (retire), so
    // resolve() never reads this.
    private final Cache<String, RubricVersionSnapshot> evaluatedVersions =
            Caffeine.newBuilder().maximumSize(100).expireAfterWrite(Duration.ofHours(1)).build();

    // version + its live checks in one lookup. Both come off the cached snapshot and are
    // detached — never save() them.
    public record ResolvedRubric(RubricVersion version, List<RubricCheck> checks) {}

    /** The live checks of one version, whatever its status. Detached: never save them. */
    public List<RubricCheck> checksOf(String rubricId, String semver) {
        RubricVersionSnapshot evaluated = semver == null || semver.isBlank()
                ? null
                : evaluatedVersions.getIfPresent(versionKey(rubricId, semver));
        return evaluated != null ? evaluated.toCheckEntities() : resolve(rubricId, semver, false).checks();
    }

    private static String versionKey(String rubricId, String semver) {
        return rubricId + ":" + Semver.normalize(semver);
    }

    private ResolvedRubric resolved(RubricVersionSnapshot snapshot) {
        if (snapshot.getStatus() == RubricVersionStatus.PUBLISHED) {
            evaluatedVersions.put(versionKey(snapshot.getRubricId(), snapshot.getSemver()), snapshot);
        }
        return new ResolvedRubric(snapshot.toVersionEntity(), snapshot.toCheckEntities());
    }

    public ResolvedRubric resolve(String rubricId, String semver, boolean publishedOnly) {
        // no semver requested → newest PUBLISHED version
        return semver == null || semver.isBlank()
                ? resolveLatest(rubricId)
                : resolveVersion(rubricId, semver, publishedOnly);
    }

    private ResolvedRubric resolveVersion(String rubricId, String requestedSemver, boolean publishedOnly) {
        // "01.2.0" and "1.2.0" are the same registered version — canonicalize here too so the
        // 404/409 messages below echo the canonical form (the cache normalizes the key itself)
        String semver = Semver.normalize(requestedSemver);
        RubricVersionSnapshot snapshot = cacheService.getVersion(rubricId, semver);
        if (snapshot == null) {
            throw new RubricVersionNotFoundException(rubricId, semver);
        }
        if (publishedOnly && !isPublished(snapshot)) {
            // Fetch first so a non-PUBLISHED version returns 409 instead of a misleading 404.
            throw new RubricLifecycleException(rubricId, semver, snapshot.getStatus(), "evaluate");
        }
        return resolved(snapshot);
    }

    private ResolvedRubric resolveLatest(String rubricId) {
        String latest = cacheService.getLatestPublishedSemver(rubricId);
        RubricVersionSnapshot snapshot = versionOrNull(rubricId, latest);
        if (!isPublished(snapshot)) {
            // stale cache (swallowed evict, or a race with retire/publish) — drop it and
            // recompute from the DB. Latest must never serve a retired version.
            if (snapshot != null) {
                cacheService.evictVersion(rubricId, latest);
            } else {
                cacheService.evictLatestPointer(rubricId);
            }
            snapshot = versionOrNull(rubricId, cacheService.getLatestPublishedSemver(rubricId));
        }
        if (!isPublished(snapshot)) {
            // same invariant as before caching: this branch only ever returns PUBLISHED
            throw new RubricVersionNotFoundException(rubricId, "latest-published");
        }
        return resolved(snapshot);
    }

    private RubricVersionSnapshot versionOrNull(String rubricId, String semver) {
        return semver == null ? null : cacheService.getVersion(rubricId, semver);
    }

    private static boolean isPublished(RubricVersionSnapshot snapshot) {
        return snapshot != null && snapshot.getStatus() == RubricVersionStatus.PUBLISHED;
    }
}
