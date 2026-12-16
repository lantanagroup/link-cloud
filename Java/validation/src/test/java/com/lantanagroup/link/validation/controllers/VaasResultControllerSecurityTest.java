
package com.lantanagroup.link.validation.controllers;

import com.lantanagroup.link.shared.services.ReportRetentionGuard;
import com.lantanagroup.link.validation.configs.MethodSecurityConfig;
import com.lantanagroup.link.validation.records.PagedData;
import com.lantanagroup.link.validation.services.RubricResultQueryService;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Nested;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.autoconfigure.web.servlet.WebMvcTest;
import org.springframework.boot.test.mock.mockito.MockBean;
import org.springframework.context.annotation.Import;
import org.springframework.data.domain.PageRequest;
import org.springframework.data.domain.Sort;
import org.springframework.security.authentication.UsernamePasswordAuthenticationToken;
import org.springframework.security.core.authority.SimpleGrantedAuthority;
import org.springframework.security.core.context.SecurityContextHolder;
import org.springframework.test.context.TestPropertySource;
import org.springframework.test.web.servlet.MockMvc;

import java.util.Arrays;
import java.util.List;
import java.util.Optional;
import java.util.UUID;

import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.verifyNoInteractions;
import static org.mockito.Mockito.when;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

/**
 * Verifies method-level authorization for report-scoped rubric results.
 * Security filters are disabled to isolate the controller's authorization
 * requirements, following RubricControllerSecurityTest.
 */
class VaasResultControllerSecurityTest {

    private static final String BASE = "/api/validation/requests";

    private static void signInWith(String... authorities) {
        SecurityContextHolder.getContext().setAuthentication(
                new UsernamePasswordAuthenticationToken(
                        "someone",
                        null,
                        Arrays.stream(authorities)
                                .map(SimpleGrantedAuthority::new)
                                .toList()));
    }

    @Nested
    @WebMvcTest(VaasResultController.class)
    @AutoConfigureMockMvc(addFilters = false)
    @Import(MethodSecurityConfig.class)
    @TestPropertySource(properties = "authentication.anonymous=false")
    @DisplayName("when callers must sign in")
    class Enforced {

        @Autowired
        private MockMvc mockMvc;

        @MockBean
        private RubricResultQueryService resultQueryService;

        @MockBean
        private ReportRetentionGuard reportRetentionGuard;

        @AfterEach
        void signOut() {
            SecurityContextHolder.clearContext();
        }

        @Test
        @DisplayName("a Link administrator can retrieve report-scoped results")
        void administrator() throws Exception {
            signInWith("ROLE_LinkAdministrator", "IsLinkAdmin");

            PageRequest pageable = PageRequest.of(
                    0, 20, Sort.by("resultId").ascending());

            when(resultQueryService.findByReport(
                    "f1", "r1", null, pageable))
                    .thenReturn(new PagedData<>(
                            List.of(), 0, 20, 0, 0));

            mockMvc.perform(get(BASE)
                            .param("facilityId", "f1")
                            .param("reportId", "r1"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.content").isEmpty());

            verify(reportRetentionGuard).requireClinicalData("r1");

            verify(resultQueryService).findByReport(
                    "f1", "r1", null, pageable);
        }

        @Test
        @DisplayName("a signed-in non-administrator cannot retrieve report-scoped results")
        void notAnAdministrator() throws Exception {
            signInWith("ROLE_LinkUser");

            mockMvc.perform(get(BASE)
                            .param("facilityId", "f1")
                            .param("reportId", "r1"))
                    .andExpect(status().isForbidden())
                    .andExpect(jsonPath("$.status").value(403));

            verifyNoInteractions(reportRetentionGuard, resultQueryService);
        }

        @Test
        @DisplayName("the administrator role without the permission is insufficient")
        void roleAlone() throws Exception {
            signInWith("ROLE_LinkAdministrator");

            mockMvc.perform(get(BASE)
                            .param("facilityId", "f1")
                            .param("reportId", "r1"))
                    .andExpect(status().isForbidden());

            verifyNoInteractions(reportRetentionGuard, resultQueryService);
        }

        @Test
        @DisplayName("an unauthenticated caller cannot retrieve report-scoped results")
        void notSignedIn() throws Exception {
            mockMvc.perform(get(BASE)
                            .param("facilityId", "f1")
                            .param("reportId", "r1"))
                    .andExpect(status().isUnauthorized())
                    .andExpect(jsonPath("$.status").value(401));

            verifyNoInteractions(reportRetentionGuard, resultQueryService);
        }

        @Test
        @DisplayName("existing request-id retrieval retains its authorization behavior")
        void existingRequestIdAccessIsPreserved() throws Exception {
            signInWith("ROLE_LinkUser");

            UUID requestId = UUID.randomUUID();

            when(resultQueryService.findByRequestId(requestId))
                    .thenReturn(Optional.empty());

            mockMvc.perform(get(BASE + "/" + requestId))
                    .andExpect(status().isNotFound());

            verify(resultQueryService).findByRequestId(requestId);
            verifyNoInteractions(reportRetentionGuard);
        }
    }

    @Nested
    @WebMvcTest(VaasResultController.class)
    @AutoConfigureMockMvc(addFilters = false)
    @Import(MethodSecurityConfig.class)
    @TestPropertySource(properties = "authentication.anonymous=true")
    @DisplayName("when the service runs with anonymous access")
    class Anonymous {

        @Autowired
        private MockMvc mockMvc;

        @MockBean
        private RubricResultQueryService resultQueryService;

        @MockBean
        private ReportRetentionGuard reportRetentionGuard;

        @AfterEach
        void signOut() {
            SecurityContextHolder.clearContext();
        }

        @Test
        @DisplayName("report-scoped results remain accessible in anonymous environments")
        void open() throws Exception {
            PageRequest pageable = PageRequest.of(
                    0, 20, Sort.by("resultId").ascending());

            when(resultQueryService.findByReport(
                    "f1", "r1", null, pageable))
                    .thenReturn(new PagedData<>(
                            List.of(), 0, 20, 0, 0));

            mockMvc.perform(get(BASE)
                            .param("facilityId", "f1")
                            .param("reportId", "r1"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.content").isEmpty());

            verify(reportRetentionGuard).requireClinicalData("r1");

            verify(resultQueryService).findByReport(
                    "f1", "r1", null, pageable);
        }
    }
}
