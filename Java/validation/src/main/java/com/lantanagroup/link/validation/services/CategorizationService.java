package com.lantanagroup.link.validation.services;

import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.shared.Timer;
import com.lantanagroup.link.shared.utils.DiagnosticNames;
import com.lantanagroup.link.validation.entities.Category;
import com.lantanagroup.link.validation.entities.CategoryRule;
import com.lantanagroup.link.validation.entities.CategorySnapshot;
import com.lantanagroup.link.validation.entities.Result;
import com.lantanagroup.link.validation.repositories.CategoryRepository;
import com.lantanagroup.link.validation.repositories.CategoryRuleRepository;
import com.lantanagroup.link.validation.repositories.ResultRepository;
import io.opentelemetry.api.common.Attributes;
import jakarta.transaction.Transactional;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.context.annotation.Scope;
import org.springframework.context.annotation.ScopedProxyMode;
import org.springframework.core.io.Resource;
import org.springframework.core.io.support.PathMatchingResourcePatternResolver;
import org.springframework.stereotype.Service;

import com.lantanagroup.link.validation.entities.ResultField;
import com.lantanagroup.link.validation.matchers.CompositeMatcher;
import com.lantanagroup.link.validation.matchers.Matcher;
import com.lantanagroup.link.validation.matchers.RegexMatcher;
import org.hl7.fhir.r4.model.OperationOutcome;
import java.io.IOException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.concurrent.ConcurrentHashMap;
import java.util.function.Function;
import java.io.InputStream;
import java.util.Arrays;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.Collection;
import java.util.EnumSet;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Objects;
import java.util.Set;
import java.util.TreeMap;
import java.util.stream.Collectors;

@Service
@Scope(value = "prototype", proxyMode = ScopedProxyMode.TARGET_CLASS)
public class CategorizationService {
    private static final Logger logger = LoggerFactory.getLogger(CategorizationService.class);

    private final ObjectMapper objectMapper;
    private final CategoryRepository categoryRepository;
    private final CategoryRuleRepository categoryRuleRepository;
    private final ResultRepository resultRepository;

    public CategorizationService(
            ObjectMapper objectMapper,
            CategoryRepository categoryRepository,
            CategoryRuleRepository categoryRuleRepository,
            ResultRepository resultRepository) {
        this.objectMapper = objectMapper;
        this.categoryRepository = categoryRepository;
        this.categoryRuleRepository = categoryRuleRepository;
        this.resultRepository = resultRepository;
    }

    /**
     * Removes any persisted categories (and their associated category_rule and result_category rows)
     * whose IDs are not present in {@code keepIds}. Intended to be called before saving an authoritative
     * set of categories (e.g. on $initialize or $bulk-import) so that stale categories do not linger.
     */
    @Transactional
    public void removeObsoleteCategories(Collection<String> keepIds) {
        Set<String> keepSet = new HashSet<>(keepIds);
        List<String> obsoleteIds = categoryRepository.findAll().stream()
                .map(Category::getId)
                .filter(id -> !keepSet.contains(id))
                .collect(Collectors.toList());
        if (obsoleteIds.isEmpty()) {
            return;
        }
        logger.info("Removing {} obsolete categories: {}", obsoleteIds.size(), obsoleteIds);
        resultRepository.deleteByCategoryIds(obsoleteIds);
        categoryRuleRepository.deleteByCategoryIdIn(obsoleteIds);
        categoryRepository.deleteByIdIn(obsoleteIds);
        categoryRepository.flush();
    }

    @Transactional
    public void saveCategorySnapshot(CategorySnapshot categorySnapshot) {
        // Category has an assigned (non-generated) ID, so save() always routes through merge(). For an
        // ID that isn't in the database yet, merge() returns a *different* managed instance than the one
        // passed in — the rule has to be attached to that instance, or the persistence context ends up
        // holding two representations of the same category.
        Category category = categoryRepository.findById(categorySnapshot.getId())
                .map(categorySnapshot::applyTo)
                .orElseGet(categorySnapshot::toCategory);
        category = categoryRepository.save(category);
        CategoryRule categoryRule = categorySnapshot.toCategoryRule(category);
        categoryRuleRepository.save(categoryRule);
    }

    @Transactional
    public void initializeCategories() throws IOException {
        logger.info("Initializing categories");
        PathMatchingResourcePatternResolver resolver = new PathMatchingResourcePatternResolver();
        Resource resource = resolver.getResource("classpath:categories.json");
        try (InputStream stream = resource.getInputStream()) {
            CategorySnapshot[] categorySnapshots = objectMapper.readValue(stream, CategorySnapshot[].class);
            Set<String> keepIds = Arrays.stream(categorySnapshots)
                    .map(CategorySnapshot::getId)
                    .collect(Collectors.toSet());
            removeObsoleteCategories(keepIds);
            for (CategorySnapshot categorySnapshot : categorySnapshots) {
                logger.debug("Initializing category: {}", categorySnapshot.getId());
                saveCategorySnapshot(categorySnapshot);
            }
        }
    }

    private void doCategorize(List<Result> results, List<CategoryRule> categoryRules) {
        doCategorize(results, categoryRules, result -> categoryRules.stream()
                .filter(Objects::nonNull)
                .filter(categoryRule -> categoryRule.getMatcher().isMatch(result))
                .map(CategoryRule::getCategory)
                .toList());
    }

    private void doCategorize(List<Result> results, List<CategoryRule> categoryRules,
                              Function<Result, List<Category>> categoriesOf) {
        int total = results.size();
        if (total == 0) {
            return;
        }

        logger.info("Categorizing validation results: 0/{}", total);
        AtomicInteger done = new AtomicInteger();
        results.parallelStream().forEach(result -> {
            result.setCategories(categoriesOf.apply(result));
            int n = done.incrementAndGet();
            if (n == total || n % 5000 == 0) {
                logger.info("Categorizing validation results: {}/{}", n, total);
            }
        });

        // Shared by the legacy $categorize flow and the rubric engine's category override, so both
        // paths log how many results a category claimed (and which categories did the claiming).
        long matched = results.stream()
                .filter(r -> r.getCategories() != null && !r.getCategories().isEmpty())
                .count();
        Map<String, Long> byCategory = results.stream()
                .filter(r -> r.getCategories() != null)
                .flatMap(r -> r.getCategories().stream())
                .collect(Collectors.groupingBy(Category::getId, TreeMap::new, Collectors.counting()));

        logger.info("Categorization matched {} of {} result(s) against {} category rule(s){}",
                matched, results.size(), categoryRules.size(),
                byCategory.isEmpty() ? "" : "; matches by category: " + byCategory);
    }

    /** Legacy (HAPI) engine and the $categorize API: loads categories with {@code findAll()}, unchanged. */
    public void categorize(List<Result> results) {
        doCategorize(results, categoryRepository.findAll().stream()
                .map(Category::getLatestRule)
                .filter(Objects::nonNull)
                .toList());
    }

    /**
     * Used by the rubric engine and the $categorize API (not the legacy $validate path). Gives the same categories
     * as {@link #categorize(List)} with less work: categories and their rules come from one query
     * ({@code findAllWithRules}) instead of one extra select per category, and rules that don't look at the
     * expression run once per distinct finding text instead of once per finding. A patient's thousands of findings
     * share a few hundred texts, and nearly every rule looks only at the text.
     */
    public void categorizeSingleQuery(List<Result> results) {
        List<CategoryRule> rules = categoryRepository.findAllWithRules().stream()
                .map(Category::getLatestRule)
                .filter(Objects::nonNull)
                .toList();
        boolean[] perResult = new boolean[rules.size()];
        for (int i = 0; i < perResult.length; i++) {
            perResult[i] = mayReadExpression(rules.get(i).getMatcher());
        }
        Map<FindingText, boolean[]> matchesByText = new ConcurrentHashMap<>();
        doCategorize(results, rules, result -> {
            boolean[] shared = matchesByText.computeIfAbsent(FindingText.of(result), text -> {
                boolean[] matches = new boolean[perResult.length];
                for (int i = 0; i < matches.length; i++) {
                    matches[i] = !perResult[i] && rules.get(i).getMatcher().isMatch(result);
                }
                return matches;
            });
            List<Category> categories = new ArrayList<>();
            for (int i = 0; i < shared.length; i++) {
                if (perResult[i] ? rules.get(i).getMatcher().isMatch(result) : shared[i]) {
                    categories.add(rules.get(i).getCategory());
                }
            }
            return Collections.unmodifiableList(categories);
        });
    }

    /** The fields FindingText holds. */
    private static final Set<ResultField> SHARED_FIELDS = Collections.unmodifiableSet(EnumSet.of(
            ResultField.SEVERITY, ResultField.CODE, ResultField.MESSAGE, ResultField.PROFILE));

    /** Every field a rule can match on (see ResultField) except the expression, which differs for each finding. */
    private record FindingText(OperationOutcome.IssueSeverity severity, OperationOutcome.IssueType code,
                               String message, String profile) {
        static FindingText of(Result result) {
            return new FindingText(result.getSeverity(), result.getCode(), result.getMessage(), result.getProfile());
        }
    }

    /** False only when every regex in the rule reads a field FindingText holds; an unknown matcher counts as true. */
    private static boolean mayReadExpression(Matcher matcher) {
        if (matcher instanceof RegexMatcher regex) {
            // Named one by one, so a field added to ResultField later is matched per finding until it joins
            // FindingText.
            return !(regex.getField() != null && SHARED_FIELDS.contains(regex.getField()));
        }
        if (matcher instanceof CompositeMatcher composite && composite.getChildren() != null) {
            return composite.getChildren().stream().anyMatch(CategorizationService::mayReadExpression);
        }
        return true;
    }

    public void categorize(List<Result> results, List<CategorySnapshot> categorySnapshots) {
        doCategorize(results, categorySnapshots.stream()
                .map(CategorySnapshot::toCategoryRule)
                .toList());
    }
}
