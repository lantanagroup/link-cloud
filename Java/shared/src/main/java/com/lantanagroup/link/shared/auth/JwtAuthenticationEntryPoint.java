package com.lantanagroup.link.shared.auth;

import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.shared.http.ApiProblems;
import jakarta.servlet.http.HttpServletRequest;
import jakarta.servlet.http.HttpServletResponse;
import org.springframework.http.HttpHeaders;
import org.springframework.http.HttpStatus;
import org.springframework.http.converter.json.ProblemDetailJacksonMixin;
import org.springframework.http.ProblemDetail;
import org.springframework.security.core.AuthenticationException;
import org.springframework.security.web.AuthenticationEntryPoint;
import org.springframework.stereotype.Component;


import java.io.IOException;

@Component
public class JwtAuthenticationEntryPoint implements AuthenticationEntryPoint {
  private final ObjectMapper mapper;

  public JwtAuthenticationEntryPoint(ObjectMapper mapper) {
    this.mapper = mapper.copy().addMixIn(ProblemDetail.class, ProblemDetailJacksonMixin.class);
  }

  @Override
  public void commence(HttpServletRequest request, HttpServletResponse response, AuthenticationException authException) throws IOException {
    response.setHeader(HttpHeaders.WWW_AUTHENTICATE, "Bearer");
    ApiProblems.write(request, response, mapper, HttpStatus.UNAUTHORIZED, "Authentication is required.");
  }

  public void accessDenied(HttpServletRequest request, HttpServletResponse response) throws IOException {
    ApiProblems.write(request, response, mapper, HttpStatus.FORBIDDEN, "You do not have permission to do this.");
  }
}
