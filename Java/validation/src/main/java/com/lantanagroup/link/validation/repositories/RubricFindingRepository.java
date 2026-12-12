
package com.lantanagroup.link.validation.repositories;

import com.lantanagroup.link.validation.entities.RubricFinding;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;
import org.springframework.stereotype.Repository;

import java.util.Collection;
import java.util.List;

@Repository
public interface RubricFindingRepository extends JpaRepository<RubricFinding, Long> {

    List<RubricFinding> findByResultId(Long resultId);

    @Query("""
            select distinct f.resultId
            from RubricFinding f
            where f.resultId in :resultIds
            and f.code in :codes
        """)
    List<Long> findResultIdsByCodes(
            @Param("resultIds") Collection<Long> resultIds,
            @Param("codes") Collection<String> codes);
}
