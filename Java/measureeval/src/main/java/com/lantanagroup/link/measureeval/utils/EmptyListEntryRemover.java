package com.lantanagroup.link.measureeval.utils;

import ca.uhn.fhir.context.BaseRuntimeChildDefinition;
import ca.uhn.fhir.context.BaseRuntimeElementCompositeDefinition;
import ca.uhn.fhir.context.BaseRuntimeElementDefinition;
import ca.uhn.fhir.context.FhirContext;
import org.hl7.fhir.instance.model.api.IBase;
import org.hl7.fhir.instance.model.api.IBaseResource;
import org.hl7.fhir.instance.model.api.IPrimitiveType;

import java.util.List;

/**
 * Removes empty entries from repeating primitive elements, such as a blank given name or address line.
 * An entry is empty when it has no value, no id and no extension, so it carries no information.
 * The CQL engine turns such an entry into a null list item, which the measure evaluator cannot convert.
 * See dev-docs/measureeval-empty-list-entries.md.
 */
public final class EmptyListEntryRemover {
    private EmptyListEntryRemover() {
    }

    /**
     * Removes the empty entries from every repeating primitive element in the resource, at any depth,
     * including in extensions and contained resources. Extensions on a primitive element are not
     * walked. The resource is changed in place.
     *
     * @return the number of entries removed
     */
    public static int removeFrom(FhirContext fhirContext, IBaseResource resource) {
        return removeFrom(fhirContext, fhirContext.getResourceDefinition(resource), resource);
    }

    private static int removeFrom(FhirContext fhirContext,
                                  BaseRuntimeElementCompositeDefinition<?> definition,
                                  IBase element) {
        int removed = 0;
        for (BaseRuntimeChildDefinition child : definition.getChildrenAndExtension()) {
            List<IBase> values = child.getAccessor().getValues(element);
            if (values.isEmpty()) {
                continue;
            }
            if (child.getMax() != 1) {
                for (int index = values.size() - 1; index >= 0; index--) {
                    if (values.get(index) instanceof IPrimitiveType<?> primitive && primitive.isEmpty()) {
                        child.getMutator().remove(element, index);
                        removed++;
                    }
                }
                values = child.getAccessor().getValues(element);
            }
            for (IBase value : values) {
                BaseRuntimeElementDefinition<?> valueDefinition = definitionOf(fhirContext, child, value);
                if (valueDefinition instanceof BaseRuntimeElementCompositeDefinition<?> composite) {
                    removed += removeFrom(fhirContext, composite, value);
                }
            }
        }
        return removed;
    }

    private static BaseRuntimeElementDefinition<?> definitionOf(FhirContext fhirContext,
                                                               BaseRuntimeChildDefinition child,
                                                               IBase value) {
        if (value instanceof IBaseResource resource) {
            return fhirContext.getResourceDefinition(resource);
        }
        return child.getChildElementDefinitionByDatatype(value.getClass());
    }
}
