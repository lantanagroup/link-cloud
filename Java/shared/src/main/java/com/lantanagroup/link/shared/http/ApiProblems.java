package com.lantanagroup.link.shared.http;

import com.fasterxml.jackson.databind.ObjectMapper;
import io.opentelemetry.api.trace.Span;
import jakarta.servlet.http.HttpServletRequest;
import jakarta.servlet.http.HttpServletResponse;
import org.springframework.http.HttpHeaders;
import org.springframework.http.HttpStatus;
import org.springframework.http.HttpStatusCode;
import org.springframework.http.MediaType;
import org.springframework.http.ProblemDetail;
import org.springframework.http.ResponseEntity;
import org.springframework.web.context.request.RequestContextHolder;
import org.springframework.web.context.request.ServletRequestAttributes;

import java.io.IOException;
import java.util.Collection;
import java.util.UUID;

public final class ApiProblems {
    public static final String SERVER_ERROR_DETAIL =
            "An error occurred in our API. Please use the trace id when requesting assistance.";

    private ApiProblems() {
    }

    public static ResponseEntity<Object> response(HttpStatusCode status, String detail, Collection<String> errors) {
        return response(status, detail, errors, HttpHeaders.EMPTY);
    }

    public static ResponseEntity<Object> response(HttpStatusCode status, String detail, Collection<String> errors,
                                                  HttpHeaders headers) {
        ProblemDetail body = ProblemDetail.forStatus(status);
        body.setDetail(detail);
        if (status.is4xxClientError() && errors != null && !errors.isEmpty()) {
            body.setProperty("errors", errors);
        }
        return response(body, status, headers, currentRequest());
    }

    static ResponseEntity<Object> response(ProblemDetail body, HttpStatusCode status, HttpHeaders headers,
                                           HttpServletRequest request) {
        HttpHeaders responseHeaders = new HttpHeaders();
        responseHeaders.putAll(headers);
        responseHeaders.remove(HttpHeaders.CONTENT_LENGTH);
        responseHeaders.setContentType(MediaType.APPLICATION_PROBLEM_JSON);
        if (status.value() == HttpStatus.UNAUTHORIZED.value() && !responseHeaders.containsKey(HttpHeaders.WWW_AUTHENTICATE)) {
            responseHeaders.set(HttpHeaders.WWW_AUTHENTICATE, "Bearer");
        }
        return new ResponseEntity<>(normalize(body, status, request), responseHeaders, status);
    }

    public static void write(HttpServletRequest request, HttpServletResponse response, ObjectMapper mapper,
                             HttpStatus status, String detail) throws IOException {
        ProblemDetail body = normalize(ProblemDetail.forStatusAndDetail(status, detail), status, request);
        response.setStatus(status.value());
        response.setContentType(MediaType.APPLICATION_PROBLEM_JSON_VALUE);
        mapper.writeValue(response.getOutputStream(), body);
    }

    private static ProblemDetail normalize(ProblemDetail body, HttpStatusCode status, HttpServletRequest request) {
        body.setStatus(status.value());
        body.setProperty("traceId", traceId(request));
        if (status.value() == HttpStatus.INTERNAL_SERVER_ERROR.value()) {
            body.setDetail(SERVER_ERROR_DETAIL);
            if (body.getProperties() != null) {
                body.getProperties().remove("exception");
            }
        }
        return body;
    }

    static String traceId(HttpServletRequest request) {
        var span = Span.current().getSpanContext();
        if (span.isValid()) {
            return span.getTraceId();
        }
        if (request == null) {
            return UUID.randomUUID().toString();
        }
        var requestId = request.getAttribute(ApiProblems.class.getName());
        if (requestId == null) {
            requestId = UUID.randomUUID().toString();
            request.setAttribute(ApiProblems.class.getName(), requestId);
        }
        return requestId.toString();
    }

    static HttpServletRequest currentRequest() {
        return RequestContextHolder.getRequestAttributes() instanceof ServletRequestAttributes attributes
                ? attributes.getRequest() : null;
    }
}
