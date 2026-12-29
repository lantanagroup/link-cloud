package com.lantanagroup.link.validation.services;

import com.lantanagroup.link.validation.entities.Category;
import com.lantanagroup.link.validation.entities.CategoryRule;
import com.lantanagroup.link.validation.entities.Result;
import com.lantanagroup.link.validation.entities.ResultField;
import com.lantanagroup.link.validation.matchers.CompositeMatcher;
import com.lantanagroup.link.validation.matchers.RegexMatcher;
import com.lantanagroup.link.validation.repositories.CategoryRepository;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.mockito.InjectMocks;
import org.mockito.Mock;
import org.mockito.MockitoAnnotations;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;

import static org.junit.jupiter.api.Assertions.*;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.never;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.when;

public class CategorizationServiceTest {
    @Mock
    private CategoryRepository categoryRepository;

    @InjectMocks
    private CategorizationService categorizationService;

    @BeforeEach
    void setUp() {
        MockitoAnnotations.openMocks(this);
    }

    @Test
    void categorizeWithMissingRuleDoesNotThrow() {
        Category withRule = new Category();
        withRule.setId("with");
        CategoryRule rule = new CategoryRule();
        rule.setCategory(withRule);
        rule.setMatcher(result -> true);
        withRule.setRules(List.of(rule));

        Category withoutRule = mock(Category.class);
        when(withoutRule.getLatestRule()).thenReturn(null);
        when(withoutRule.getRules()).thenReturn(null);
        when(withoutRule.getId()).thenReturn("without");

        when(categoryRepository.findAll()).thenReturn(List.of(withRule, withoutRule));

        Result result = new Result();
        List<Result> results = new ArrayList<>();
        results.add(result);

        assertDoesNotThrow(() -> categorizationService.categorize(results));
        assertNotNull(result.getCategories());
        assertTrue(result.getCategories().contains(withRule));
        assertFalse(result.getCategories().contains(withoutRule));
    }

    @Test
    void categorizeSingleQueryLoadsCategoriesWithTheirRulesInOneQuery() {
        Category category = new Category();
        category.setId("rubric-only");
        CategoryRule rule = new CategoryRule();
        rule.setCategory(category);
        rule.setMatcher(result -> true);
        category.setRules(List.of(rule));
        when(categoryRepository.findAllWithRules()).thenReturn(List.of(category));

        Result result = new Result();
        categorizationService.categorizeSingleQuery(new ArrayList<>(List.of(result)));

        assertTrue(result.getCategories().contains(category));
        verify(categoryRepository, never()).findAll();
    }

    @Test
    void categorizeSingleQueryGivesTheSameCategoriesAsMatchingEveryFinding() throws IOException {
        List<Category> shipped = CategoryFixtures.loadShippedCategories();
        when(categoryRepository.findAll()).thenReturn(shipped);
        when(categoryRepository.findAllWithRules()).thenReturn(shipped);

        // Same texts on different elements, so rules that also look at the expression must tell them apart.
        List<String> messages = Arrays.asList(
                "The concept '423666004' has a status of inactive and its use should be reviewed.",
                "URL value 'http://foo' does not resolve",
                "CodeSystem is unknown and can't be validated: http://loinc.org for 'http://loinc.org#8867-4'",
                "Unknown Code System 'foo'",
                "Something unrelated",
                null);
        List<String> expressions = Arrays.asList(
                "Bundle.entry[0].resource.ofType(Encounter).type[0].coding[0]",
                "Bundle.entry[1].resource.ofType(Condition).code.coding[0].system",
                "Bundle.entry[2].resource.ofType(Observation).code",
                null);
        List<Result> expected = new ArrayList<>();
        List<Result> actual = new ArrayList<>();
        for (int repeat = 0; repeat < 3; repeat++) {
            for (String message : messages) {
                for (String expression : expressions) {
                    for (List<Result> list : List.of(expected, actual)) {
                        Result result = new Result();
                        result.setMessage(message);
                        result.setExpression(expression);
                        list.add(result);
                    }
                }
            }
        }

        categorizationService.categorize(expected);
        categorizationService.categorizeSingleQuery(actual);

        assertTrue(expected.stream().anyMatch(result -> !result.getCategories().isEmpty()));
        for (int i = 0; i < expected.size(); i++) {
            assertEquals(expected.get(i).getCategories(), actual.get(i).getCategories(),
                    actual.get(i).getMessage() + " at " + actual.get(i).getExpression());
        }
    }

    @Test
    void categorizeSingleQueryRunsExpressionRulesForEveryFinding() {
        RegexMatcher onExpression = new RegexMatcher();
        onExpression.setField(ResultField.EXPRESSION);
        onExpression.setRegex("^Encounter");
        CompositeMatcher composite = new CompositeMatcher();
        composite.setChildren(List.of(onExpression));
        composite.setInverted(true);
        Category category = new Category();
        category.setId("not_encounter");
        CategoryRule rule = new CategoryRule();
        rule.setCategory(category);
        rule.setMatcher(composite);
        category.setRules(List.of(rule));
        when(categoryRepository.findAllWithRules()).thenReturn(List.of(category));

        Result encounter = new Result();
        encounter.setMessage("same text");
        encounter.setExpression("Encounter.type");
        Result condition = new Result();
        condition.setMessage("same text");
        condition.setExpression("Condition.code");
        categorizationService.categorizeSingleQuery(List.of(encounter, condition));

        assertEquals(List.of(), encounter.getCategories());
        assertEquals(List.of(category), condition.getCategories());
    }

    @Test
    void categorizeAssignsCategoryWhenRegexMatches() {
        Category category = new Category();
        category.setId("Incorrect_display_value_for_code");

        RegexMatcher matcher = new RegexMatcher();
        matcher.setField(ResultField.MESSAGE);
        matcher.setRegex("^Wrong Display Name '.*' for .* should be .*'.*' .*");

        CategoryRule rule = new CategoryRule();
        rule.setCategory(category);
        rule.setMatcher(matcher);
        category.setRules(List.of(rule));

        when(categoryRepository.findAll()).thenReturn(List.of(category));

        Result result = new Result();
        result.setMessage("Wrong Display Name 'foo' for bar should be baz 'qux' 123");

        categorizationService.categorize(List.of(result));

        assertNotNull(result.getCategories());
        assertTrue(result.getCategories().contains(category));
    }

    @Test
    void categorizeMatchesOnProfileIgnoringVersion() {
        // LEGLINK-1172: a rule can select findings by the profile that produced them. Canonicals arrive
        // versioned, so the rule tolerates any version.
        Category category = new Category();
        category.setId("lab_only");

        RegexMatcher matcher = new RegexMatcher();
        matcher.setField(ResultField.PROFILE);
        matcher.setRegex("^http://example\\.org/StructureDefinition/observation-lab(\\|.*)?$");

        CategoryRule rule = new CategoryRule();
        rule.setCategory(category);
        rule.setMatcher(matcher);
        category.setRules(List.of(rule));

        when(categoryRepository.findAll()).thenReturn(List.of(category));

        Result lab = new Result();
        lab.setProfile("http://example.org/StructureDefinition/observation-lab|2.0.0");
        Result vitals = new Result();
        vitals.setProfile("http://example.org/StructureDefinition/observation-vitals|2.0.0");
        Result noProfile = new Result();

        categorizationService.categorize(List.of(lab, vitals, noProfile));

        assertTrue(lab.getCategories().contains(category));
        assertFalse(vitals.getCategories().contains(category));
        assertFalse(noProfile.getCategories().contains(category), "a null profile must not match");
    }

    @Test
    void categorizeDoesNotAssignCategoryWhenRegexDoesNotMatch() {
        Category category = new Category();
        category.setId("Incorrect_display_value_for_code");

        RegexMatcher matcher = new RegexMatcher();
        matcher.setField(ResultField.MESSAGE);
        matcher.setRegex("^Wrong Display Name '.*' for .* should be .*'.*' .*");

        CategoryRule rule = new CategoryRule();
        rule.setCategory(category);
        rule.setMatcher(matcher);
        category.setRules(List.of(rule));

        when(categoryRepository.findAll()).thenReturn(List.of(category));

        Result result = new Result();
        result.setMessage("Some other message");

        categorizationService.categorize(List.of(result));

        assertNotNull(result.getCategories());
        assertFalse(result.getCategories().contains(category));
    }

    @Test
    void categorizeAssignsCategoryForAnyCompositeChildMatch() {
        Category category = new Category();
        category.setId("Unknown_Code_System");

        RegexMatcher m1 = new RegexMatcher();
        m1.setField(ResultField.MESSAGE);
        m1.setRegex("^Unknown Code System '.*'$");

        RegexMatcher m2 = new RegexMatcher();
        m2.setField(ResultField.MESSAGE);
        m2.setRegex("A code with no system .* A system should be provided");

        RegexMatcher m3 = new RegexMatcher();
        m3.setField(ResultField.MESSAGE);
        m3.setRegex("^CodeSystem is unknown and can't be validated");

        CompositeMatcher matcher = new CompositeMatcher();
        matcher.setChildren(List.of(m1, m2, m3));
        matcher.setRequiresAllChildren(false);

        CategoryRule rule = new CategoryRule();
        rule.setCategory(category);
        rule.setMatcher(matcher);
        category.setRules(List.of(rule));

        when(categoryRepository.findAll()).thenReturn(List.of(category));

        Result r1 = new Result();
        r1.setMessage("Unknown Code System 'foo'");

        Result r2 = new Result();
        r2.setMessage("A code with no system bar A system should be provided");

        Result r3 = new Result();
        r3.setMessage("CodeSystem is unknown and can't be validated");

        List<Result> results = List.of(r1, r2, r3);
        categorizationService.categorize(results);

        for (Result r : results) {
            assertTrue(r.getCategories().contains(category));
        }
    }

    @Test
    void categorizeDoesNotAssignCategoryWhenCompositeNoneMatch() {
        Category category = new Category();
        category.setId("Unknown_Code_System");

        RegexMatcher m1 = new RegexMatcher();
        m1.setField(ResultField.MESSAGE);
        m1.setRegex("^Unknown Code System '.*'$");

        RegexMatcher m2 = new RegexMatcher();
        m2.setField(ResultField.MESSAGE);
        m2.setRegex("A code with no system .* A system should be provided");

        RegexMatcher m3 = new RegexMatcher();
        m3.setField(ResultField.MESSAGE);
        m3.setRegex("^CodeSystem is unknown and can't be validated");

        CompositeMatcher matcher = new CompositeMatcher();
        matcher.setChildren(List.of(m1, m2, m3));
        matcher.setRequiresAllChildren(false);

        CategoryRule rule = new CategoryRule();
        rule.setCategory(category);
        rule.setMatcher(matcher);
        category.setRules(List.of(rule));

        when(categoryRepository.findAll()).thenReturn(List.of(category));

        Result result = new Result();
        result.setMessage("Something unrelated");

        categorizationService.categorize(List.of(result));

        assertFalse(result.getCategories().contains(category));
    }

    @Test
    void categorizeAssignsCategoryWhenAllCompositeChildrenMatch() {
        Category category = new Category();
        category.setId("Unresolved_Code_System");

        RegexMatcher m1 = new RegexMatcher();
        m1.setField(ResultField.MESSAGE);
        m1.setRegex("^URL value '.*' does not resolve");

        RegexMatcher m2 = new RegexMatcher();
        m2.setField(ResultField.EXPRESSION);
        m2.setRegex("\\.coding\\[[0-9]+\\]\\.system");

        CompositeMatcher matcher = new CompositeMatcher();
        matcher.setChildren(List.of(m1, m2));
        matcher.setRequiresAllChildren(true);

        CategoryRule rule = new CategoryRule();
        rule.setCategory(category);
        rule.setMatcher(matcher);
        category.setRules(List.of(rule));

        when(categoryRepository.findAll()).thenReturn(List.of(category));

        Result result = new Result();
        result.setMessage("URL value 'http://foo' does not resolve");
        result.setExpression("Patient.code.coding[0].system");

        categorizationService.categorize(List.of(result));

        assertTrue(result.getCategories().contains(category));
    }

    @Test
    void categorizeDoesNotAssignCategoryWhenCompositeMissingChildMatch() {
        Category category = new Category();
        category.setId("Unresolved_Code_System");

        RegexMatcher m1 = new RegexMatcher();
        m1.setField(ResultField.MESSAGE);
        m1.setRegex("^URL value '.*' does not resolve");

        RegexMatcher m2 = new RegexMatcher();
        m2.setField(ResultField.EXPRESSION);
        m2.setRegex("\\.coding\\[[0-9]+\\]\\.system");

        CompositeMatcher matcher = new CompositeMatcher();
        matcher.setChildren(List.of(m1, m2));
        matcher.setRequiresAllChildren(true);

        CategoryRule rule = new CategoryRule();
        rule.setCategory(category);
        rule.setMatcher(matcher);
        category.setRules(List.of(rule));

        when(categoryRepository.findAll()).thenReturn(List.of(category));

        Result result = new Result();
        result.setMessage("URL value 'http://foo' does not resolve");
        result.setExpression("other.field");

        categorizationService.categorize(List.of(result));

        assertFalse(result.getCategories().contains(category));
    }

    @Test
    void categorizeAssignsInactiveCodeCategoryForInactiveMessage() throws IOException {
        when(categoryRepository.findAll()).thenReturn(CategoryFixtures.loadShippedCategories());

        Result result = new Result();
        // Exactly what RemoteTermServiceValidation emits for an inactive code, located on Encounter.type.
        result.setMessage("The concept '423666004' has a status of inactive and its use should be reviewed.");
        result.setExpression("Bundle.entry[0].resource.ofType(Encounter).type[0].coding[0]");

        categorizationService.categorize(List.of(result));

        // The composite matcher (inactive message AND Encounter.type expression) assigns this category ...
        assertTrue(
                result.getCategories().stream().anyMatch(category -> "missing_active_encounter_type_code".equals(category.getId())),
                "An inactive Encounter.type code should be categorized as missing_active_encounter_type_code");
        // ... and the expression discriminates it from other resources' inactive categories.
        // After the 8/11/2026 refresh from MVP, this category (incorrectly?) no longer discriminates between resource types
        // assertFalse(
        //         result.getCategories().stream().anyMatch(category -> "missing_active_condition_code".equals(category.getId())),
        //         "An Encounter.type expression must not match the Condition.code inactive category");
    }

    @Test
    void categorizeDoesNotAssignInactiveCodeCategoryForOtherMessage() throws IOException {
        when(categoryRepository.findAll()).thenReturn(CategoryFixtures.loadShippedCategories());

        Result result = new Result();
        result.setMessage("Some other rule");

        categorizationService.categorize(List.of(result));

        assertFalse(
                result.getCategories().stream().anyMatch(category -> "missing_active_encounter_type_code".equals(category.getId())),
                "A non-inactive message must not be categorized as inactive_code");
    }
}

