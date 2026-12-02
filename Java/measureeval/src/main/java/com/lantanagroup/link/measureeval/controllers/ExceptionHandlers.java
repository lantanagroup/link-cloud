package com.lantanagroup.link.measureeval.controllers;

import com.lantanagroup.link.shared.exceptions.FhirParseException;
import com.lantanagroup.link.shared.exceptions.ValidationException;
import com.lantanagroup.link.shared.http.ApiExceptionHandler;
import com.lantanagroup.link.shared.http.ApiProblems;
import org.springframework.core.Ordered;
import org.springframework.core.annotation.Order;
import org.springframework.http.HttpStatus;
import org.springframework.http.ResponseEntity;
import org.springframework.web.bind.annotation.ExceptionHandler;
import org.springframework.web.bind.annotation.RestControllerAdvice;

@RestControllerAdvice
@Order(Ordered.HIGHEST_PRECEDENCE)
public class ExceptionHandlers extends ApiExceptionHandler {
    @ExceptionHandler(FhirParseException.class)
    public ResponseEntity<Object> handleFhirParse(FhirParseException exception) {
        return ApiProblems.response(HttpStatus.BAD_REQUEST, exception.getMessage(), null);
    }

    @ExceptionHandler(ValidationException.class)
    public ResponseEntity<Object> handleValidation(ValidationException exception) {
        return ApiProblems.response(HttpStatus.BAD_REQUEST, "Request validation failed", exception.getErrors());
    }
}
