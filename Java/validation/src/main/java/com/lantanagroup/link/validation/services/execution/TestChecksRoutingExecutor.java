package com.lantanagroup.link.validation.services.execution;

import java.util.List;
import java.util.concurrent.AbstractExecutorService;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.TimeUnit;

/**
 * A pool of the rubric engine that keeps $test-checks apart from the evaluations the Kafka pipeline waits for. Work
 * handed over by a thread that runs a test of checks goes to the tests' pool, all other work to the engine's own, so
 * a large bundle someone tries checks against cannot hold the threads a patient's validation needs.
 *
 * <p>The thread decides, rather than the caller choosing a pool, because HAPI's validator takes one executor for all
 * its validations; a second validator would build its own copy of the validator's caches.
 *
 * <p>Shutting this down shuts down the engine's pool only: the tests' pool is shared by every instance and is closed
 * by whoever made it.
 */
public final class TestChecksRoutingExecutor extends AbstractExecutorService {

    private static final ThreadLocal<Boolean> RUNS_TEST_CHECKS = new ThreadLocal<>();

    private final ExecutorService enginePool;
    private final ExecutorService testChecksPool;

    public TestChecksRoutingExecutor(ExecutorService enginePool, ExecutorService testChecksPool) {
        this.enginePool = enginePool;
        this.testChecksPool = testChecksPool;
    }

    /** Marks the calling thread as one that runs tests of checks and nothing else. It stays marked until it ends. */
    public static void markTestChecksThread() {
        RUNS_TEST_CHECKS.set(Boolean.TRUE);
    }

    @Override
    public void execute(Runnable command) {
        (Boolean.TRUE.equals(RUNS_TEST_CHECKS.get()) ? testChecksPool : enginePool).execute(command);
    }

    @Override
    public void shutdown() {
        enginePool.shutdown();
    }

    @Override
    public List<Runnable> shutdownNow() {
        return enginePool.shutdownNow();
    }

    @Override
    public boolean isShutdown() {
        return enginePool.isShutdown();
    }

    @Override
    public boolean isTerminated() {
        return enginePool.isTerminated();
    }

    @Override
    public boolean awaitTermination(long timeout, TimeUnit unit) throws InterruptedException {
        return enginePool.awaitTermination(timeout, unit);
    }
}
