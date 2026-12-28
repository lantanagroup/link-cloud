package com.lantanagroup.link.validation.services;

import com.lantanagroup.link.validation.entities.RubricFinding;
import com.lantanagroup.link.validation.entities.RubricResult;
import com.lantanagroup.link.validation.repositories.RubricFindingRepository;
import com.lantanagroup.link.validation.repositories.RubricResultRepository;
import jakarta.persistence.EntityManager;
import jakarta.persistence.PersistenceContext;
import lombok.RequiredArgsConstructor;
import org.hibernate.Session;
import org.springframework.stereotype.Component;
import org.springframework.transaction.annotation.Transactional;

import java.util.List;


@Component
@RequiredArgsConstructor
public class RubricResultPersister {

    /**
     * JDBC batch size for the rubric findings of one patient (thousands of rows). Applied to this transaction's
     * session only, so the legacy engine's result saving keeps the service-wide setting.
     */
    static final int FINDING_BATCH_SIZE = 100;

    private final RubricResultRepository rubricResultRepository;
    private final RubricFindingRepository rubricFindingRepository;

    @PersistenceContext
    private EntityManager entityManager;

    @Transactional
    public void persist(RubricResult result, List<RubricFinding> findings) {
        if (entityManager != null) {
            entityManager.unwrap(Session.class).setJdbcBatchSize(FINDING_BATCH_SIZE);
        }
        rubricResultRepository.save(result);
        // result_id is DB-sequence-generated and only known once the row above is saved, so the
        // findings (built beforehand by ResultEnvelopeAssembler) get it wired in here.
        findings.forEach(f -> f.setResultId(result.getResultId()));
        rubricFindingRepository.saveAll(findings);
    }
}
