package com.lantanagroup.link.validation.services;

import com.lantanagroup.link.validation.entities.Rubric;
import com.lantanagroup.link.validation.entities.RubricLifecycleEvent;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.exceptions.InvalidRubricRequestException;
import com.lantanagroup.link.validation.exceptions.RubricNotFoundException;
import com.lantanagroup.link.validation.exceptions.RubricVersionNotFoundException;
import com.lantanagroup.link.validation.models.PageParams;
import com.lantanagroup.link.validation.models.RubricIdSemverCheckDto;
import com.lantanagroup.link.validation.models.RubricIdVersionsDto;
import com.lantanagroup.link.validation.models.RubricSearchRequest;
import com.lantanagroup.link.validation.models.RubricVersionPayloadDto;
import com.lantanagroup.link.validation.models.Semver;
import com.lantanagroup.link.validation.records.PagedData;
import com.lantanagroup.link.validation.records.RubricSearch;
import com.lantanagroup.link.validation.records.RubricSearchResult;
import com.lantanagroup.link.validation.records.RubricSearchSort;
import com.lantanagroup.link.validation.records.RubricVersionKey;
import com.lantanagroup.link.validation.records.RubricVersionRef;
import com.lantanagroup.link.validation.repositories.RubricCheckRepository;
import com.lantanagroup.link.validation.repositories.RubricLifecycleEventRepository;
import com.lantanagroup.link.validation.repositories.RubricRepository;
import com.lantanagroup.link.validation.repositories.RubricSpecifications;
import com.lantanagroup.link.validation.repositories.RubricVersionRepository;
import lombok.RequiredArgsConstructor;
import org.springframework.data.domain.Page;
import org.springframework.data.domain.PageRequest;
import org.springframework.data.domain.Pageable;
import org.springframework.data.domain.Sort;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

import java.util.ArrayList;
import java.util.Collection;
import java.util.Comparator;
import java.util.EnumMap;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import java.util.TreeSet;
import java.util.regex.Pattern;
import java.util.stream.Collectors;

/**
 * Reads the rubric registry: searches and lists rubrics, their versions, owners and history, and checks whether an id
 * and a semver are free. Changes nothing.
 */
@Service
@RequiredArgsConstructor
public class RubricQueryService {

    private static final Pattern SEMVER = Pattern.compile(RubricVersionPayloadDto.SEMVER_PATTERN);

    /** The fewest characters the rubric id search takes, once spaces are trimmed. */
    public static final int ID_SEARCH_MIN_LENGTH = 3;
    /** The most characters the rubric id search takes: the longest a rubric id can be. */
    public static final int ID_SEARCH_MAX_LENGTH = RubricVersionPayloadDto.ID_MAX_LENGTH;

    private final RubricRepository rubricRepository;
    private final RubricVersionRepository rubricVersionRepository;
    private final RubricCheckRepository rubricCheckRepository;
    private final RubricLifecycleEventRepository lifecycleEventRepository;

    /**
     * Searches rubrics as the search request asks: its filters, its sort and its page. Each rubric comes with only the
     * versions the filters keep.
     *
     * Runs in one read-only transaction, so the page of rubrics and their versions come from the same view of the data.
     *
     * @throws InvalidRubricRequestException when the sort names a field or direction the search does not offer
     */
    @Transactional(readOnly = true)
    public RubricSearchResult search(RubricSearchRequest request) {
        RubricSearch search = request.toSearch();
        Page<Rubric> rubrics = searchPage(search, request.sortOrDefault(), request.pageOrDefault(),
                request.sizeOrDefault());
        return new RubricSearchResult(rubrics, listedVersionsByRubricId(
                rubrics.getContent().stream().map(Rubric::getRubricId).toList(), search), versionStatusCounts());
    }

    /**
     * How many versions are in each status across all rubrics, in one grouped query. Every status is present,
     * 0 when it has none. Always read from the table, so a save, publish, retire or delete shows at once.
     */
    @Transactional(readOnly = true)
    public Map<RubricVersionStatus, Long> versionStatusCounts() {
        Map<RubricVersionStatus, Long> counts = new EnumMap<>(RubricVersionStatus.class);
        for (RubricVersionStatus status : RubricVersionStatus.values()) {
            counts.put(status, 0L);
        }
        for (Object[] row : rubricVersionRepository.countGroupedByStatus()) {
            counts.put((RubricVersionStatus) row[0], ((Number) row[1]).longValue());
        }
        return counts;
    }

    // Ties always end on the id, so rubrics keep one order from page to page.
    private Page<Rubric> searchPage(RubricSearch search, String sort, int page, int size) {
        RubricSearchSort order = RubricSearchSort.parse(sort);
        return switch (order.field()) {
            case "updatedAt" -> searchRubricsByLatestVersionUpdate(search, order.direction(), page, size);
            default -> searchRubrics(search, PageRequest.of(page, size, Sort.by(order.direction(), "rubricId")));
        };
    }

    /** Rubrics matching the search, paged and sorted as asked. */
    public Page<Rubric> searchRubrics(RubricSearch search, Pageable pageable) {
        return rubricRepository.findAll(RubricSpecifications.matching(search), pageable);
    }

    /**
     * Rubrics matching the search, paged, ordered by the newest update among their listed versions, then by id.
     *
     * @param page zero-based page index
     * @param size page size
     */
    public Page<Rubric> searchRubricsByLatestVersionUpdate(RubricSearch search, Sort.Direction direction, int page,
                                                          int size) {
        return rubricRepository.findAll(RubricSpecifications.matching(search)
                        .and(RubricSpecifications.orderedByLatestListedVersionUpdate(search, direction)),
                PageRequest.of(page, size));
    }

    /**
     * The versions the search lists for each of these rubrics, newest semver first. A rubric with none is absent.
     */
    public Map<String, List<RubricVersion>> listedVersionsByRubricId(Collection<String> rubricIds,
                                                                     RubricSearch search) {
        if (rubricIds.isEmpty()) return Map.of();
        // summaries: the search shows no definition, so none is read
        return groupNewestFirst(rubricVersionRepository.findSummaries(
                RubricSpecifications.listedVersionsOf(rubricIds, search)));
    }

    /**
     * One page of the rubric ids that contain the text, case ignored, in order, each with every version it has,
     * newest first. Versions of every status are included. Paged by rubric id, so a rubric's versions are never split
     * across pages. Two queries, neither reading a definition: the page of ids, then the versions of those ids only.
     * A rubric with no versions is not found.
     *
     * @param search the text to find; spaces around it are trimmed
     * @param paging the page asked for, already checked against the rules of {@link PageParams}
     * @throws InvalidRubricRequestException when the text is missing, or after trimming is shorter than
     *                                       {@link #ID_SEARCH_MIN_LENGTH} or longer than {@link #ID_SEARCH_MAX_LENGTH}
     */
    @Transactional(readOnly = true)
    public PagedData<RubricIdVersionsDto> searchRubricIds(String search, PageParams paging) {
        String text = search != null ? search.strip() : "";
        if (text.length() < ID_SEARCH_MIN_LENGTH) {
            throw new InvalidRubricRequestException(
                    "at least " + ID_SEARCH_MIN_LENGTH + " characters required");
        }
        if (text.length() > ID_SEARCH_MAX_LENGTH) {
            throw new InvalidRubricRequestException(
                    "at most " + ID_SEARCH_MAX_LENGTH + " characters only");
        }
        Page<String> ids = rubricRepository.findIdsLike(RubricSpecifications.containsPattern(text),
                PageRequest.of(paging.pageOrDefault(), paging.sizeOrDefault()));
        Map<String, List<RubricIdVersionsDto.Version>> versionsById = new HashMap<>();
        if (ids.hasContent()) {
            for (RubricVersionRef ref : rubricVersionRepository.findRefsByRubricIdIn(ids.getContent())) {
                versionsById.computeIfAbsent(ref.rubricId(), id -> new ArrayList<>())
                        .add(new RubricIdVersionsDto.Version(ref.semver(), ref.description()));
            }
        }
        return PagedData.from(ids, id -> new RubricIdVersionsDto(id, versionsById.getOrDefault(id, List.of()).stream()
                .sorted(Comparator.comparing(RubricIdVersionsDto.Version::semver, Semver.valueComparator()).reversed())
                .toList()));
    }

    /** Every owner a rubric has, in order, for a filter to offer. */
    public List<String> listOwners() {
        return rubricRepository.findDistinctOwners();
    }

    /**
     * Every owner a live version has, once each whatever its case, in alphabetical order with case ignored: the values
     * the rubric list's owner filter matches. A blank owner is left out; versions without an owner are found with
     * {@code noOwner} instead. Of two spellings that differ only in case, the one first in alphabetical order with
     * case kept is shown.
     */
    @Transactional(readOnly = true)
    public List<String> listVersionOwners() {
        TreeSet<String> owners = new TreeSet<>(String.CASE_INSENSITIVE_ORDER);
        rubricVersionRepository.findDistinctLiveVersionOwners().stream()
                .filter(owner -> !owner.isBlank())
                .sorted()
                .forEach(owners::add);
        return List.copyOf(owners);
    }

    /** How many checks each of these versions has. A version with none is absent from the map. */
    public Map<Long, Integer> checkCounts(Collection<Long> rubricVersionIds) {
        if (rubricVersionIds.isEmpty()) return Map.of();
        Map<Long, Integer> counts = new HashMap<>();
        for (Object[] row : rubricCheckRepository.countLiveByRubricVersionIdIn(rubricVersionIds)) {
            counts.put((Long) row[0], ((Number) row[1]).intValue());
        }
        return counts;
    }

    // status filter is optional: when set, only rubrics having at least one version in
    // that status come back. Either way a rubric whose versions are all soft deleted does not
    public Page<Rubric> listRubrics(RubricVersionStatus status, Pageable pageable) {
        return status != null
                ? rubricRepository.findByVersionStatus(status, pageable)
                : rubricRepository.findWithLiveVersion(pageable);
    }

    public Rubric getRubric(String rubricId) {
        return rubricRepository.findWithLiveVersionById(rubricId)
                .orElseThrow(() -> new RubricNotFoundException(rubricId));
    }

    public Optional<String> latestPublishedSemver(String rubricId) {
        return latestPublishedSemver(rubricVersionRepository.findSummariesByRubricIdAndStatus(rubricId,
                RubricVersionStatus.PUBLISHED));
    }

    /** The highest semver among the PUBLISHED versions in this list, for a caller that has them loaded already. */
    public static Optional<String> latestPublishedSemver(Collection<RubricVersion> versions) {
        return versions.stream()
                .filter(v -> v.getStatus() == RubricVersionStatus.PUBLISHED)
                .max(Semver.versionComparator())
                .map(RubricVersion::getSemver);
    }

    // Batch-load versions for a set of rubrics, grouped by rubric id and sorted newest-first per rubric.
    // Used by the rubric list endpoint to avoid an N+1 query. Optional status filter trims the
    // versions to that status only.
    public Map<String, List<RubricVersion>> versionsByRubricId(Collection<String> rubricIds,
                                                               RubricVersionStatus status) {
        if (rubricIds.isEmpty()) return Map.of();
        List<RubricVersion> versions = status != null
                ? rubricVersionRepository.findSummariesByRubricIdInAndStatus(rubricIds, status)
                : rubricVersionRepository.findSummariesByRubricIdIn(rubricIds);
        return groupNewestFirst(versions);
    }

    private static Map<String, List<RubricVersion>> groupNewestFirst(List<RubricVersion> versions) {
        Map<String, List<RubricVersion>> grouped = versions.stream()
                .collect(Collectors.groupingBy(RubricVersion::getRubricId));
        grouped.values().forEach(list -> list.sort(Semver.versionComparator().reversed()));
        return grouped;
    }

    public List<RubricVersion> listVersions(String rubricId, RubricVersionStatus status) {
        if (!rubricRepository.existsWithLiveVersionById(rubricId)) {
            throw new RubricNotFoundException(rubricId);
        }
        return versionSummaries(rubricId, status);
    }

    /**
     * The versions of a rubric the caller has already found, newest semver first, without their definition JSON
     * and without checking again that the rubric exists. Optional status filter.
     */
    public List<RubricVersion> versionSummaries(String rubricId, RubricVersionStatus status) {
        List<RubricVersion> versions = status != null
                ? rubricVersionRepository.findSummariesByRubricIdAndStatus(rubricId, status)
                : rubricVersionRepository.findSummariesByRubricId(rubricId);
        return versions.stream().sorted(Semver.versionComparator().reversed()).toList();
    }

    public RubricVersion getVersion(String rubricId, String semver) {
        final String normalizedSemver = Semver.normalize(semver);
        return rubricVersionRepository.findByRubricIdAndSemverAndDeletedFalse(rubricId, normalizedSemver)
                .orElseThrow(() -> new RubricVersionNotFoundException(rubricId, normalizedSemver));
    }

    /**
     * The semver and status of every version of a rubric, newest first. Only those two columns are read, not the
     * versions' definitions. A rubric with no versions gives an empty list.
     */
    public List<RubricVersionKey> listVersionKeys(String rubricId) {
        return rubricVersionRepository.findKeysByRubricId(rubricId).stream()
                .sorted(Comparator.comparing(RubricVersionKey::semver, Semver.valueComparator()).reversed())
                .toList();
    }

    public Optional<RubricVersion> findVersion(String rubricId, String semver) {
        return rubricVersionRepository.findByRubricIdAndSemverAndDeletedFalse(rubricId, Semver.normalize(semver));
    }

    public List<RubricLifecycleEvent> listLifecycleEvents(String rubricId) {
        if (!rubricRepository.existsWithLiveVersionById(rubricId)) {
            throw new RubricNotFoundException(rubricId);
        }
        return lifecycleEventRepository.findByRubricIdOrderByOccurredAtDesc(rubricId);
    }

    /**
     * Checks an id and a semver being typed for a new version, by the same rules a save applies, and says whether
     * each is already taken. Nothing is created, and a bad form is an answer, not an error.
     *
     * <p>Only a valid id is looked up, and only a valid semver: neither could have been saved otherwise. A valid
     * semver is looked up in the normalised form saves use, so {@code 01.2.3} finds {@code 1.2.3}.
     */
    @Transactional(readOnly = true)
    public RubricIdSemverCheckDto checkIdAndSemver(String rubricId, String semver) {
        // the id rules of a save (RubricVersionPayloadDto): length and form, nothing trimmed
        boolean idValid = RubricDefinitionValidator.isValidId(rubricId);
        boolean idExists = idValid && rubricRepository.existsWithLiveVersionById(rubricId);
        // one query gives both whether the version is taken and the highest version. Only each version's semver and
        // status are read, not its definition
        List<RubricVersionKey> versions = idExists ? rubricVersionRepository.findKeysByRubricId(rubricId) : List.of();

        boolean semverValid = isRegistrableSemver(semver);
        Optional<RubricVersionKey> existing = Optional.empty();
        if (semverValid) {
            String normalized = Semver.normalize(semver);
            existing = versions.stream().filter(v -> normalized.equals(v.semver())).findFirst();
        }

        return new RubricIdSemverCheckDto(
                new RubricIdSemverCheckDto.IdCheck(rubricId, idValid, idExists),
                new RubricIdSemverCheckDto.SemverCheck(semver, semverValid, existing.isPresent(),
                        existing.map(RubricVersionKey::status).orElse(null)),
                suggestSemver(versions));
    }

    // the semver rules of a save (RubricVersionPayloadDto and RubricDefinitionValidator): at most 32 characters,
    // MAJOR.MINOR.PATCH with nothing around it, each number in range, and not 0.0.0
    private static boolean isRegistrableSemver(String semver) {
        return semver != null
                && semver.length() <= RubricVersionPayloadDto.SEMVER_MAX_LENGTH
                && SEMVER.matcher(semver).matches()
                && Semver.tryParse(semver).map(v -> !v.isZero()).orElse(false);
    }

    // The highest version with its patch number plus one; 1.0.0 when there is none. Stored values that are not
    // versions are skipped. Should that bump not be a registrable version (the patch is at its largest, or the
    // result is over 32 characters), the minor is bumped instead, then the major: each is still higher than every
    // version there is, so still free. Null only if even the major cannot be bumped.
    private static String suggestSemver(List<RubricVersionKey> versions) {
        Optional<Semver> highest = versions.stream()
                .map(v -> Semver.tryParse(v.semver()))
                .flatMap(Optional::stream)
                .max(Comparator.naturalOrder());
        if (highest.isEmpty()) {
            return "1.0.0";
        }
        Semver h = highest.get();
        List<String> candidates = new ArrayList<>(3);
        if (h.patch() < Long.MAX_VALUE) {
            candidates.add(h.major() + "." + h.minor() + "." + (h.patch() + 1));
        }
        if (h.minor() < Long.MAX_VALUE) {
            candidates.add(h.major() + "." + (h.minor() + 1) + ".0");
        }
        if (h.major() < Long.MAX_VALUE) {
            candidates.add((h.major() + 1) + ".0.0");
        }
        return candidates.stream().filter(RubricQueryService::isRegistrableSemver).findFirst().orElse(null);
    }
}
