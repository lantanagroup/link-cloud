package com.lantanagroup.link.validation.enums;

import com.lantanagroup.link.validation.records.RubricSearchSort;

/**
 * The columns of the rubric list, in display order. A column is sortable when the search can sort on it
 * ({@link RubricSearchSort#FIELDS}), so what the list offers and what the search accepts cannot differ.
 */
public enum RubricListColumn {
    RUBRIC("rubricTitle", "Rubric", false, false, true),
    DIMENSIONS("dimensions", "Dimensions", true, true, true),
    UPDATED_ON("updatedAt", "Updated on", false, true, true),
    STATUS("status", "Status", true, true, true),
    OWNER("rubricOwner", "Owner", false, true, false),
    CREATED_ON("createdAt", "Created on", false, true, false),
    ACTIONS("actions", "Actions", false, false, true);

    private final String fieldName;
    private final String label;
    private final boolean filterable;
    private final boolean optional;
    private final boolean defaultSelected;

    RubricListColumn(String fieldName, String label, boolean filterable, boolean optional, boolean defaultSelected) {
        this.fieldName = fieldName;
        this.label = label;
        this.filterable = filterable;
        this.optional = optional;
        this.defaultSelected = defaultSelected;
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

    /** True when the list shows it until the user chooses otherwise. Always true for a column that is not optional. */
    public boolean isDefaultSelected() {
        return defaultSelected;
    }
}
