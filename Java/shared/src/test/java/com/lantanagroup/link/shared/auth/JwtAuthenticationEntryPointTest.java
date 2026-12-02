package com.lantanagroup.link.shared.auth;

import com.fasterxml.jackson.databind.ObjectMapper;
import io.opentelemetry.api.trace.Span;
import io.opentelemetry.api.trace.SpanContext;
import io.opentelemetry.api.trace.TraceFlags;
import io.opentelemetry.api.trace.TraceState;
import org.junit.jupiter.api.Test;
import org.springframework.http.HttpHeaders;
import org.springframework.http.MediaType;
import org.springframework.mock.web.MockHttpServletRequest;
import org.springframework.mock.web.MockHttpServletResponse;
import org.springframework.security.authentication.InsufficientAuthenticationException;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertNull;

class JwtAuthenticationEntryPointTest {
    private final ObjectMapper mapper = new ObjectMapper();
    private final JwtAuthenticationEntryPoint entryPoint = new JwtAuthenticationEntryPoint(mapper);

    @Test
    void challengeIncludesBearerHeaderAndUsesActiveTraceId() throws Exception {
        String traceId = "0af7651916cd43dd8448eb211c80319c";
        var span = Span.wrap(SpanContext.create(traceId, "b7ad6b7169203331", TraceFlags.getSampled(), TraceState.getDefault()));
        var response = new MockHttpServletResponse();
        try (var scope = span.makeCurrent()) {
            entryPoint.commence(new MockHttpServletRequest(), response, new InsufficientAuthenticationException("secret"));
        }

        var problem = mapper.readTree(response.getContentAsByteArray());
        assertEquals(401, response.getStatus());
        assertEquals("Bearer", response.getHeader(HttpHeaders.WWW_AUTHENTICATE));
        assertEquals(MediaType.APPLICATION_PROBLEM_JSON_VALUE, response.getContentType());
        assertEquals(401, problem.path("status").asInt());
        assertEquals(traceId, problem.path("traceId").asText());
        assertEquals("Authentication is required.", problem.path("detail").asText());
    }

    @Test
    void accessDeniedIncludesFallbackTraceId() throws Exception {
        var response = new MockHttpServletResponse();
        entryPoint.accessDenied(new MockHttpServletRequest(), response);

        var problem = mapper.readTree(response.getContentAsByteArray());
        assertEquals(403, response.getStatus());
        assertNull(response.getHeader(HttpHeaders.WWW_AUTHENTICATE));
        assertEquals(MediaType.APPLICATION_PROBLEM_JSON_VALUE, response.getContentType());
        assertEquals(403, problem.path("status").asInt());
        assertFalse(problem.path("traceId").asText().isBlank());
    }
}
