package com.lantanagroup.link.validation.enums;

import com.lantanagroup.link.validation.records.RubricSearchSort;

/**
 * The columns of the rubric list, in display order. A column is sortable when the search can sort on it
 * ({@link RubricSearchSort#FIELDS}), so what the list offers and what the search accepts cannot differ.
 */
public enum RubricListColumn {
    RUBRIC("rubricTitle", "Rubric", false, false),
    DIMENSIONS("dimensions", "Dimensions", true, true),
    UPDATED_ON("updatedAt", "Updated on", false, true),
    STATUS("status", "Status", true, true),
    OWNER("rubricOwner", "Owner", false, true),
    CREATED_ON("createdAt", "Created on", false, true),
    ACTIONS("actions", "Actions", false, false);

    private final String fieldName;
    private final String label;
    private final boolean filterable;
    private final boolean optional;

    RubricListColumn(String fieldName, String label, boolean filterable, boolean optional) {
        this.fieldName = fieldName;
        this.label = label;
        this.filterable = filterable;
        this.optional = optional;
    }

    /** The field the column shows, as the list response names it; for a sortable column, also its sort field. */
    public String getFieldName() {
        return fieldName;
    }

    /** The column heading. */
    public String getLabel() {
        return label;
    }

    /** True when the search can filter on it. */
    public boolean isFilterable() {
        return filterable;
    }

    public boolean isSortable() {
        return RubricSearchSort.FIELDS.contains(fieldName);
    }

    /** True when the user may hide it; false for a column that is always shown. */
    public boolean isOptional() {
        return optional;
    }
}
