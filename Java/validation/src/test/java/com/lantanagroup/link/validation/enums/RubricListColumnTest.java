package com.lantanagroup.link.validation.enums;

import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.models.RubricSearchRequest;
import com.lantanagroup.link.validation.models.RubricSettingsDto.ListColumnSetting;
import com.lantanagroup.link.validation.records.RubricSearchSort;
import org.junit.jupiter.api.Test;

import java.util.Arrays;
import java.util.List;

import static org.assertj.core.api.Assertions.assertThat;

class RubricListColumnTest {

    @Test
    void theColumnsAreInTheDisplayOrder() {
        assertThat(Arrays.stream(RubricListColumn.values()).map(RubricListColumn::getLabel))
                .containsExactly("Rubric", "Dimensions", "Updated on", "Status", "Owner", "Created on", "Actions");
    }

    @Test
    void everyColumnHasANameAndALabelAndTheNamesAreUnique() {
        assertThat(Arrays.stream(RubricListColumn.values()).map(RubricListColumn::getFieldName))
                .doesNotContainNull().doesNotHaveDuplicates().allMatch(n -> !n.isBlank());
        assertThat(Arrays.stream(RubricListColumn.values()).map(RubricListColumn::getLabel)).allMatch(l -> !l.isBlank());
    }

    @Test
    void theColumnsThatAreAlwaysShownAreRubricAndActions() {
        assertThat(Arrays.stream(RubricListColumn.values()).filter(c -> !c.isOptional()))
                .containsExactly(RubricListColumn.RUBRIC, RubricListColumn.ACTIONS);
    }

    @Test
    void ownerAndCreatedOnAreTheOnlyColumnsNotShownByDefault() {
        assertThat(Arrays.stream(RubricListColumn.values()).filter(c -> !c.isDefaultSelected()))
                .containsExactly(RubricListColumn.OWNER, RubricListColumn.CREATED_ON);
    }

    @Test
    void aColumnThatIsAlwaysShownIsShownByDefault() {
        assertThat(Arrays.stream(RubricListColumn.values()).filter(c -> !c.isOptional()))
                .allMatch(RubricListColumn::isDefaultSelected);
    }

    @Test
    void aSortableColumnIsOneTheSearchCanSortOn() {
        List<RubricListColumn> sortable = Arrays.stream(RubricListColumn.values()).filter(RubricListColumn::isSortable).toList();

        assertThat(sortable).containsExactly(RubricListColumn.RUBRIC, RubricListColumn.UPDATED_ON);
        for (RubricListColumn column : sortable) {
            assertThat(RubricSearchSort.parse(column.getFieldName() + ",desc").field()).isEqualTo(column.getFieldName());
        }
    }

    @Test
    void aColumnThatIsNotSortableIsRefusedBySortAndEverySortFieldIsAColumn() {
        for (RubricListColumn column : RubricListColumn.values()) {
            if (!column.isSortable()) {
                assertThat(RubricSearchSort.FIELDS).doesNotContain(column.getFieldName());
            }
        }
        // the Rubric column is named and sorted by the rubric's id; the title is not a sort field
        assertThat(RubricSearchSort.FIELDS).containsExactly("rubricId", "updatedAt");
        assertThat(RubricListColumn.RUBRIC.getFieldName()).isEqualTo("rubricId");
    }

    @Test
    void theFilterableColumnsAreTheOnesTheSearchFiltersOn() {
        List<String> filters = Arrays.stream(RubricSearchRequest.class.getRecordComponents())
                .map(java.lang.reflect.RecordComponent::getName).toList();

        assertThat(Arrays.stream(RubricListColumn.values()).filter(RubricListColumn::isFilterable))
                .containsExactly(RubricListColumn.DIMENSIONS, RubricListColumn.STATUS, RubricListColumn.OWNER);
        // "dimensions" is filtered with the request's "dimension", "rubricOwner" with "owner" and "noOwner"
        assertThat(filters).contains("status", "dimension", "owner", "noOwner");
    }

    @Test
    void aColumnSettingIsWrittenWithTheFlagNamesTheContractGives() throws Exception {
        JsonNode json = new ObjectMapper().valueToTree(new ListColumnSetting("updatedAt", "Updated on", false, true, true, false));

        assertThat(json.fieldNames()).toIterable()
                .containsExactlyInAnyOrder("name", "label", "isFilterable", "isSortable", "isOptional",
                        "isDefaultSelected");
        assertThat(json.get("isDefaultSelected").asBoolean()).isFalse();
        assertThat(json.get("isSortable").asBoolean()).isTrue();
        assertThat(json.get("isFilterable").asBoolean()).isFalse();
    }
}
