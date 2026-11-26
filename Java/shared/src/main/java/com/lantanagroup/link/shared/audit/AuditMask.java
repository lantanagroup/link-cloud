package com.lantanagroup.link.shared.audit;

import java.lang.annotation.ElementType;
import java.lang.annotation.Retention;
import java.lang.annotation.RetentionPolicy;
import java.lang.annotation.Target;

/**
 * Marks a property whose old and new values must be recorded as {@code [redacted]} in an audit event, in
 * addition to the names and patterns every service shares.
 * <p>
 * On a field it masks the property of the same name, whatever the case. Where the getter has another name
 * (field {@code socialSecurityNumber}, getter {@code getSsn}) put it on the getter: a marked field with no
 * getter of its own name cannot be matched to the getter that shows it, so every property of the class is
 * masked until the mark is on that getter or the field has a getter of its own name.
 * <p>
 * The mark covers one property. Where a second getter returns the same value, mark that getter too.
 */
@Target({ElementType.FIELD, ElementType.METHOD})
@Retention(RetentionPolicy.RUNTIME)
public @interface AuditMask {
}
