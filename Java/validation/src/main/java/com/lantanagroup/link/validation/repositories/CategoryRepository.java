package com.lantanagroup.link.validation.repositories;

import com.lantanagroup.link.validation.entities.Category;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Query;
import org.springframework.stereotype.Repository;

import java.util.Collection;
import java.util.List;

@Repository
public interface CategoryRepository extends JpaRepository<Category, String> {
    void deleteByIdIn(Collection<String> ids);

    /**
     * Loads every category together with its rules in a single query. {@code findAll()} fetches the
     * EAGER {@code rules} collection with one extra select per category (N+1), which is paid on
     * every categorization.
     */
    @Query("select distinct c from Category c left join fetch c.rules")
    List<Category> findAllWithRules();
}
