# Translates every .cql file in /work/cql to JSON ELM in /work/elm. Built and run by the import tool.
FROM maven:3-eclipse-temurin-17 AS build
WORKDIR /build
COPY pom.xml ./
RUN mvn -q -B dependency:copy-dependencies -DoutputDirectory=/translator

FROM eclipse-temurin:17-jre
COPY --from=build /translator /translator
ENTRYPOINT ["java", "-cp", "/translator/*", "org.cqframework.cql.cql2elm.cli.Main", \
    "-input", "/work/cql", "-output", "/work/elm", "-f", "JSON", \
    "-locators", "true", "-result-types", "true", "-signatures", "All"]
