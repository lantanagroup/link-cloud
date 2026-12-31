package com.lantanagroup.link.validation.controllers;

import com.lantanagroup.link.shared.http.ApiExceptionHandler;
import com.lantanagroup.link.shared.http.ApiProblems;
import com.lantanagroup.link.shared.utils.LogUtils;
import com.lantanagroup.link.validation.exceptions.InvalidRubricDefinitionException;
import com.lantanagroup.link.validation.exceptions.InvalidRubricRequestException;
import com.lantanagroup.link.validation.exceptions.PayloadParseException;
import com.lantanagroup.link.validation.exceptions.RubricCheckTestBusyException;
import com.lantanagroup.link.validation.exceptions.RubricDryRunRequiredException;
import com.lantanagroup.link.validation.exceptions.RubricInUseException;
import com.lantanagroup.link.validation.exceptions.RubricLifecycleException;
import com.lantanagroup.link.validation.exceptions.RubricNotFoundException;
import com.lantanagroup.link.validation.exceptions.RubricPreconditionFailedException;
import com.lantanagroup.link.validation.exceptions.RubricSampleUnavailableException;
import com.lantanagroup.link.validation.exceptions.RubricVersionConflictException;
import com.lantanagroup.link.validation.exceptions.RubricVersionNotFoundException;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.beans.TypeMismatchException;
import org.springframework.core.Ordered;
import org.springframework.core.annotation.Order;
import org.springframework.dao.PessimisticLockingFailureException;
import org.springframework.http.HttpHeaders;
import org.springframework.http.HttpStatus;
import org.springframework.http.HttpStatusCode;
import org.springframework.http.MediaType;
import org.springframework.http.ResponseEntity;
import org.springframework.http.converter.HttpMessageNotReadableException;
import org.springframework.web.HttpMediaTypeNotSupportedException;
import org.springframework.web.bind.MethodArgumentNotValidException;
import org.springframework.web.bind.annotation.ExceptionHandler;
import org.springframework.web.bind.annotation.RestControllerAdvice;
import org.springframework.web.context.request.RequestAttributes;
import org.springframework.web.context.request.WebRequest;
import org.springframework.web.method.HandlerMethod;
import org.springframework.web.method.annotation.MethodArgumentTypeMismatchException;
import org.springframework.web.servlet.HandlerMapping;

import java.util.List;

@RestControllerAdvice
@Order(Ordered.HIGHEST_PRECEDENCE)
public class GlobalExceptionHandler extends ApiExceptionHandler {
    private static final Logger logger = LoggerFactory.getLogger(GlobalExceptionHandler.class);
    private static final String MISSING_BODY_MARKER = "Required request body is missing";
    static final String RUBRIC_CONCURRENT_CHANGE =
            "The rubric was changed by another request at the same time; read it again and retry";

    @ExceptionHandler({RubricNotFoundException.class, RubricVersionNotFoundException.class})
    public ResponseEntity<Object> handleNotFound(RuntimeException ex) {
        logger.warn("Rubric registry lookup failed: {}", LogUtils.sanitize(ex.getMessage()));
        return ApiProblems.response(HttpStatus.NOT_FOUND, ex.getMessage(), null);
    }

    @ExceptionHandler({
            RubricVersionConflictException.class,
            RubricLifecycleException.class,
            RubricDryRunRequiredException.class,
            RubricInUseException.class
    })
    public ResponseEntity<Object> handleConflict(RuntimeException ex) {
        logger.warn("Rubric lifecycle conflict: {}", LogUtils.sanitize(ex.getMessage()));
        return ApiProblems.response(HttpStatus.CONFLICT, ex.getMessage(), null);
    }

    /**
     * A rubric write that the database stopped because another request held the same rows, as when a draft is saved
     * and published at the same moment and the database picks the save as the deadlock victim. The losing
     * transaction is rolled back, so nothing was changed: it is a conflict the caller can retry, not a server
     * failure. Only the rubric APIs answer it this way; anywhere else it stays a 500.
     */
    @ExceptionHandler(PessimisticLockingFailureException.class)
    public ResponseEntity<Object> handleLockConflict(PessimisticLockingFailureException ex, WebRequest request) {
        if (!(request.getAttribute(HandlerMapping.BEST_MATCHING_HANDLER_ATTRIBUTE, RequestAttributes.SCOPE_REQUEST)
                instanceof HandlerMethod handler && RubricController.class.isAssignableFrom(handler.getBeanType()))) {
            return handleUnexpected(ex, request);
        }
        logger.warn("Rubric write lost a database lock conflict to another request: {}",
                LogUtils.sanitize(ex.getMostSpecificCause().getMessage()));
        return ApiProblems.response(HttpStatus.CONFLICT, RUBRIC_CONCURRENT_CHANGE, null);
    }

    @ExceptionHandler(RubricSampleUnavailableException.class)
    public ResponseEntity<Object> handleSampleUnavailable(RubricSampleUnavailableException ex) {
        logger.warn("The rubric sample was asked for and is not available: {}", LogUtils.sanitize(ex.getMessage()));
        return ApiProblems.response(HttpStatus.SERVICE_UNAVAILABLE, ex.getMessage(), null);
    }

    @ExceptionHandler(RubricCheckTestBusyException.class)
    public ResponseEntity<Object> handleCheckTestBusy(RubricCheckTestBusyException ex) {
        logger.warn("A test of checks was refused: {}", LogUtils.sanitize(ex.getMessage()));
        return ApiProblems.response(HttpStatus.SERVICE_UNAVAILABLE, ex.getMessage(), null);
    }

    @ExceptionHandler(RubricPreconditionFailedException.class)
    public ResponseEntity<Object> handlePreconditionFailed(RubricPreconditionFailedException ex) {
        logger.warn("Rubric save precondition failed: {}", LogUtils.sanitize(ex.getMessage()));
        return ApiProblems.response(HttpStatus.PRECONDITION_FAILED, ex.getMessage(), null);
    }

    @ExceptionHandler(InvalidRubricDefinitionException.class)
    public ResponseEntity<Object> handleInvalidDefinition(InvalidRubricDefinitionException ex) {
        logger.warn("Rejected rubric definition: {} {}",
                LogUtils.sanitize(ex.getMessage()), LogUtils.sanitize(ex.getErrors()));
        return ApiProblems.response(HttpStatus.BAD_REQUEST, ex.getMessage(), ex.getErrors());
    }

    @ExceptionHandler(InvalidRubricRequestException.class)
    public ResponseEntity<Object> handleInvalidRubricRequest(InvalidRubricRequestException ex) {
        logger.warn("Rejected validation request: {} {}",
                LogUtils.sanitize(ex.getMessage()), LogUtils.sanitize(ex.getErrors()));
        return ApiProblems.response(HttpStatus.BAD_REQUEST, ex.getMessage(), ex.getErrors());
    }

    @ExceptionHandler(PayloadParseException.class)
    public ResponseEntity<Object> handlePayloadParse(PayloadParseException ex) {
        logger.warn("Rejected validation request: {}", LogUtils.sanitize(ex.getMessage()));
        return ApiProblems.response(HttpStatus.BAD_REQUEST, ex.getMessage(), null);
    }

    @Override
    protected ResponseEntity<Object> handleMethodArgumentNotValid(
            MethodArgumentNotValidException ex, HttpHeaders headers, HttpStatusCode status, WebRequest request) {
        List<String> errors = ex.getBindingResult().getFieldErrors().stream()
                .map(e -> e.getField() + ": " + e.getDefaultMessage())
                .toList();
        logger.warn("Rejected invalid request payload: {}", LogUtils.sanitize(errors.toString()));
        return ApiProblems.response(status, "Request validation failed", errors, headers);
    }

    @Override
    protected ResponseEntity<Object> handleHttpMessageNotReadable(
            HttpMessageNotReadableException ex, HttpHeaders headers, HttpStatusCode status, WebRequest request) {
        logger.warn("Rejected unreadable request body: {}", LogUtils.sanitize(ex.getMostSpecificCause().getMessage()));
        boolean missingBody = ex.getMessage() != null && ex.getMessage().contains(MISSING_BODY_MARKER);
        String error = missingBody ? "body should not be empty" : "body is not valid JSON";
        return ApiProblems.response(status, "Request validation failed", List.of(error), headers);
    }

    @Override
    protected ResponseEntity<Object> handleHttpMediaTypeNotSupported(
            HttpMediaTypeNotSupportedException ex, HttpHeaders headers, HttpStatusCode status, WebRequest request) {
        MediaType contentType = ex.getContentType();
        logger.warn("Rejected unsupported content type: {}", LogUtils.sanitize(String.valueOf(contentType)));
        String error = contentType == null ? "Content-Type is missing"
                : "Content-Type '" + contentType + "' is not supported";
        return ApiProblems.response(status, "Unsupported media type", List.of(error), headers);
    }

    @Override
    protected ResponseEntity<Object> handleTypeMismatch(
            TypeMismatchException ex, HttpHeaders headers, HttpStatusCode status, WebRequest request) {
        String name = ex instanceof MethodArgumentTypeMismatchException mismatch
                ? mismatch.getName()
                : ex.getPropertyName();
        String message = name == null ? "Invalid parameter value" : "Invalid value for parameter '" + name + "'";
        logger.warn("Rejected request parameter: {}", LogUtils.sanitize(message));
        return ApiProblems.response(status, message, null, headers);
    }
}
