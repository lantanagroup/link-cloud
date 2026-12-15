package com.lantanagroup.link.measureeval.services;

import com.mongodb.ConnectionString;
import com.mongodb.MongoClientSettings;
import com.mongodb.client.MongoClient;
import com.mongodb.client.MongoClients;
import com.mongodb.event.CommandListener;
import com.mongodb.event.CommandStartedEvent;
import org.bson.Document;
import org.springframework.data.mongodb.core.MongoTemplate;
import org.testcontainers.containers.GenericContainer;

import java.util.List;
import java.util.concurrent.CopyOnWriteArrayList;
import java.util.concurrent.TimeUnit;

/**
 * A real MongoDB for a test, with the commands sent to it recorded and a way to make it fail them. It does not
 * behave like Cosmos DB: it never throttles, and it accepts compound indexes over arrays, which Cosmos DB does not.
 */
class MongoTestDatabase implements AutoCloseable {
    static final String NAME = "measureeval-test";

    final MongoTemplate template;

    private final MongoClient client;
    private final List<String> commands = new CopyOnWriteArrayList<>();

    MongoTestDatabase(GenericContainer<?> mongo) {
        this("mongodb://%s:%d".formatted(mongo.getHost(), mongo.getMappedPort(27017)));
    }

    MongoTestDatabase(String uri) {
        client = MongoClients.create(MongoClientSettings.builder()
                .applyConnectionString(new ConnectionString(uri))
                .applyToClusterSettings(cluster -> cluster.serverSelectionTimeout(5, TimeUnit.SECONDS))
                .addCommandListener(new CommandListener() {
                    @Override
                    public void commandStarted(CommandStartedEvent event) {
                        commands.add(event.getCommandName());
                    }
                })
                .build());
        template = new MongoTemplate(client, NAME);
    }

    /** The same image the local stack uses; test commands are on so that {@link #failNext} works. */
    static GenericContainer<?> container() {
        return new GenericContainer<>("mongo:6-jammy")
                .withCommand("mongod", "--bind_ip_all", "--setParameter", "enableTestCommands=1")
                .withExposedPorts(27017);
    }

    void reset() {
        stopFailing();
        drop();
        commands.clear();
    }

    void drop() {
        client.getDatabase(NAME).drop();
    }

    long commandCount(String name) {
        return commands.stream().filter(name::equals).count();
    }

    /** Lets {@code skip} of these commands through, then fails every one with the error code. */
    void failAfter(String command, int skip, int errorCode) {
        failPoint(new Document("skip", skip), command, new Document("errorCode", errorCode));
    }

    /** Fails the next {@code times} of these commands with the error code, and lets the rest through. */
    void failNext(String command, int times, int errorCode) {
        failPoint(new Document("times", times), command, new Document("errorCode", errorCode));
    }

    /** Drops the connection on every one of these commands. */
    void disconnectOn(String command) {
        failPoint(new Document("skip", 0), command, new Document("closeConnection", true));
    }

    void stopFailing() {
        client.getDatabase("admin").runCommand(new Document("configureFailPoint", "failCommand").append("mode", "off"));
    }

    private void failPoint(Document mode, String command, Document failure) {
        client.getDatabase("admin").runCommand(new Document("configureFailPoint", "failCommand")
                .append("mode", mode)
                .append("data", failure.append("failCommands", List.of(command))));
    }

    @Override
    public void close() {
        client.close();
    }
}
