package com.lantanagroup.link.measureeval.services;

import com.lantanagroup.link.measureeval.entities.PatientReportingEvaluationStatus;
import com.lantanagroup.link.measureeval.entities.Resource;
import org.bson.Document;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.mockito.ArgumentCaptor;
import org.springframework.data.mongodb.core.MongoOperations;
import org.springframework.data.mongodb.core.index.IndexDefinition;
import org.springframework.data.mongodb.core.index.IndexOperations;

import java.util.List;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.Mockito.atLeastOnce;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.when;

class IndexCreatorTest {
    private final MongoOperations mongoOperations = mock(MongoOperations.class);
    private final IndexOperations statusIndexes = mock(IndexOperations.class);
    private final IndexOperations resourceIndexes = mock(IndexOperations.class);

    @BeforeEach
    void setUp() {
        when(mongoOperations.indexOps(PatientReportingEvaluationStatus.class)).thenReturn(statusIndexes);
        when(mongoOperations.indexOps(Resource.class)).thenReturn(resourceIndexes);
    }

    @Test
    void statusDocuments_areIndexedByCorrelationAndByReport() {
        new IndexCreator(mongoOperations).contextRefreshed();

        assertEquals(
                List.of(new Document("facilityId", 1).append("correlationId", 1),
                        // On its own: Cosmos DB cannot build a compound index over the reports array.
                        new Document("reports.reportTrackingId", 1)),
                keysEnsuredOn(statusIndexes));
    }

    @Test
    void resources_areIndexedByCorrelation() {
        new IndexCreator(mongoOperations).contextRefreshed();

        assertEquals(List.of(new Document("facilityId", 1).append("correlationId", 1)), keysEnsuredOn(resourceIndexes));
    }

    @Test
    void indexThatCannotBeCreated_doesNotStopTheOthers() {
        when(statusIndexes.ensureIndex(any())).thenThrow(new IllegalStateException("index build failed"));

        new IndexCreator(mongoOperations).contextRefreshed();

        assertEquals(2, keysEnsuredOn(statusIndexes).size());
        assertEquals(1, keysEnsuredOn(resourceIndexes).size());
    }

    private static List<Document> keysEnsuredOn(IndexOperations indexes) {
        ArgumentCaptor<IndexDefinition> ensured = ArgumentCaptor.forClass(IndexDefinition.class);
        verify(indexes, atLeastOnce()).ensureIndex(ensured.capture());
        return ensured.getAllValues().stream().map(IndexDefinition::getIndexKeys).toList();
    }
}
