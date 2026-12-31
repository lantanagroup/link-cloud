package com.lantanagroup.link.validation.services.execution.executors;

import com.lantanagroup.link.shared.utils.LogUtils;
import org.slf4j.Logger;

import java.util.Arrays;

/**
 * Debug messages about the data being checked, with every argument sanitized. The executors write one for each code
 * they look at, so the sanitizing is only paid for when debug logging is on.
 */
final class SanitizedLog {

    private SanitizedLog() {
    }

    static void debug(Logger log, String message, Object... arguments) {
        if (log.isDebugEnabled()) {
            log.debug(message, Arrays.stream(arguments).map(LogUtils::sanitize).toArray());
        }
    }
}
