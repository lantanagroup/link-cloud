
package com.lantanagroup.link.validation.repositories;

import com.lantanagroup.link.validation.entities.RubricResult;
import org.springframework.data.domain.Page;
import org.springframework.data.domain.Pageable;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.stereotype.Repository;

import java.util.Optional;
import java.util.UUID;

@Repository
public interface RubricResultRepository extends JpaRepository<RubricResult, Long> {

    Optional<RubricResult> findByRequestId(UUID requestId);

    Page<RubricResult> findByFacilityIdAndReportId(
            String facilityId,
            String reportId,
            Pageable pageable);

    Page<RubricResult> findByFacilityIdAndReportIdAndPatientId(
            String facilityId,
            String reportId,
            String patientId,
            Pageable pageable);
}
