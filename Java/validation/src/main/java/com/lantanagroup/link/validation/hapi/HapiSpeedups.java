package com.lantanagroup.link.validation.hapi;

import net.bytebuddy.ByteBuddy;
import net.bytebuddy.asm.Advice;
import net.bytebuddy.description.type.TypeDescription;
import net.bytebuddy.dynamic.ClassFileLocator;
import net.bytebuddy.dynamic.DynamicType;
import net.bytebuddy.jar.asm.ClassReader;
import net.bytebuddy.jar.asm.ClassVisitor;
import net.bytebuddy.jar.asm.ClassWriter;
import net.bytebuddy.jar.asm.FieldVisitor;
import net.bytebuddy.jar.asm.MethodVisitor;
import net.bytebuddy.jar.asm.Opcodes;
import net.bytebuddy.pool.TypePool;

import java.lang.invoke.MethodHandles;
import java.security.MessageDigest;
import java.util.ArrayList;
import java.util.HexFormat;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.TimeoutException;
import java.util.function.BiPredicate;
import java.util.function.Predicate;
import java.util.function.UnaryOperator;

import static net.bytebuddy.matcher.ElementMatchers.isConstructor;
import static net.bytebuddy.matcher.ElementMatchers.named;
import static net.bytebuddy.matcher.ElementMatchers.takesArguments;

/**
 * Makes the installed HAPI library call {@link HapiFastPath}, without keeping a copy of any HAPI class. At startup it
 * compares the HAPI code each speed-up stands in for with the code the speed-up was tested against. The same: the
 * speed-up is added to the class as it loads. Anything else (HAPI changed that code, moved it, or is gone): HAPI is
 * left exactly as shipped, which is slower and gives the same results. It never stops the service from starting.
 *
 * <p>When HAPI has fixed the problem itself, the status says so and the speed-up can be deleted. To get a speed-up back
 * after HAPI changed its code in any other way: read the new code and check that {@link HapiFastPath} still gives the
 * same answers, and add the fingerprint from the startup warning to that speed-up's {@code tested} set.
 */
public final class HapiSpeedups {

    /**
     * What became of one speed-up, for the log.
     *
     * @param fixedByHapi not applied because the installed HAPI no longer has the problem
     */
    public record Status(String name, boolean applied, boolean fixedByHapi, String detail) {
    }

    /**
     * @param target      the HAPI class to speed up
     * @param helper      a class nested in the target; it gives access to the target's package, and is part of the
     *                    code compared
     * @param compared    which of the target's methods (access flags, name) the speed-up depends on
     * @param tested      fingerprints of the versions of that code the speed-up was tested against
     * @param fixed       whether HAPI's target class no longer has the problem. Only decides what is logged
     * @param instrument  adds the speed-up
     */
    private record Speedup(String name, String target, String helper, BiPredicate<Integer, String> compared,
                           Set<String> tested, Predicate<byte[]> fixed,
                           UnaryOperator<DynamicType.Builder<?>> instrument) {
    }

    private static final List<Speedup> SPEEDUPS = List.of(
            new Speedup("regex matching without a thread per value",
                    "org.hl7.fhir.utilities.regex.RegexTimeout",
                    "org.hl7.fhir.utilities.regex.RegexTimeout$InterruptibleCharSequence",
                    (access, name) -> name.equals("matches") || name.equals("executeWithTimeout")
                            || name.startsWith("lambda$matches$") || name.equals("<clinit>"),
                    Set.of("8703e798ea85c44a0f3a8a0149b74514"),
                    HapiSpeedups::matchesWithoutThreads,
                    builder -> builder.visit(Advice.to(MatchesAdvice.class).on(named("matches")
                            .and(takesArguments(CharSequence.class, String.class, long.class))))),
            new Speedup("one OID registry for all entries",
                    "org.hl7.fhir.utilities.OIDUtilities",
                    "org.hl7.fhir.utilities.OIDUtilities$OIDInfo",
                    // The static helpers can't reach an instance's registry, so changes to them don't matter.
                    (access, name) -> (access & Opcodes.ACC_STATIC) == 0 || (access & Opcodes.ACC_SYNTHETIC) != 0
                            || name.equals("<clinit>"),
                    Set.of("e222e4cdda386e1a3a52355b97f83811"),
                    HapiSpeedups::sharesOidRegistry,
                    builder -> builder
                            .visit(Advice.to(LoadRegistryAdvice.class).on(named("loadOIDsFromCSV")))
                            .visit(Advice.to(ConstructorAdvice.class).on(isConstructor()))));

    private static List<Status> statuses;

    private HapiSpeedups() {
    }

    /** Call before anything uses HAPI: a class that is already loaded can't be changed, and stays as shipped. */
    public static synchronized List<Status> install() {
        if (statuses == null) {
            List<Status> results = new ArrayList<>();
            for (Speedup speedup : SPEEDUPS) {
                results.add(install(speedup));
            }
            statuses = List.copyOf(results);
        }
        return statuses;
    }

    /** What {@link #install} did; empty when it has not run, as in tests that don't start from main. */
    public static synchronized List<Status> statuses() {
        return statuses == null ? List.of() : statuses;
    }

    private static Status install(Speedup speedup) {
        ClassLoader loader = HapiSpeedups.class.getClassLoader();
        ClassFileLocator locator = ClassFileLocator.ForClassLoader.of(loader);
        try {
            if (speedup.fixed().test(locator.locate(speedup.target()).resolve())) {
                return new Status(speedup.name(), false, true, "HAPI does this itself now");
            }
            String found = fingerprint(speedup, locator);
            if (!speedup.tested().contains(found)) {
                return new Status(speedup.name(), false, false,
                        "HAPI's code differs from the code this was tested against (fingerprint " + found + ")");
            }
            TypeDescription target = TypePool.Default.of(locator).describe(speedup.target()).resolve();
            byte[] faster;
            try (DynamicType.Unloaded<?> type = speedup.instrument()
                    .apply(new ByteBuddy().redefine(target, locator)).make()) {
                faster = type.getBytes();
            }
            Class<?> neighbour = Class.forName(speedup.helper(), false, loader);
            MethodHandles.privateLookupIn(neighbour, MethodHandles.lookup()).defineClass(faster);
            return new Status(speedup.name(), true, false, "HAPI's code is the code this was tested against");
        } catch (Exception | LinkageError e) {
            return new Status(speedup.name(), false, false, e.toString());
        }
    }

    /** HAPI matches on the calling thread: it still has the method, and the class uses nothing that runs threads. */
    private static boolean matchesWithoutThreads(byte[] regexTimeout) {
        boolean[] seen = new boolean[2];
        new ClassReader(regexTimeout).accept(new ClassVisitor(Opcodes.ASM9) {
            @Override
            public MethodVisitor visitMethod(int access, String name, String descriptor, String signature,
                                             String[] exceptions) {
                seen[0] |= name.equals("matches")
                        && descriptor.equals("(Ljava/lang/CharSequence;Ljava/lang/String;J)Z");
                return new MethodVisitor(Opcodes.ASM9) {
                    @Override
                    public void visitMethodInsn(int opcode, String owner, String called, String calledDescriptor,
                                                boolean isInterface) {
                        seen[1] |= owner.startsWith("java/lang/Thread")
                                || (owner.startsWith("java/util/concurrent/")
                                && !owner.startsWith("java/util/concurrent/Concurrent")
                                && !owner.equals("java/util/concurrent/TimeUnit")
                                && !owner.equals("java/util/concurrent/TimeoutException"));
                    }
                };
            }
        }, ClassReader.SKIP_DEBUG | ClassReader.SKIP_FRAMES);
        return seen[0] && !seen[1];
    }

    /** HAPI keeps one registry for all instances: there is a static map, and the constructor does not read the file. */
    private static boolean sharesOidRegistry(byte[] oidUtilities) {
        boolean[] seen = new boolean[2];
        new ClassReader(oidUtilities).accept(new ClassVisitor(Opcodes.ASM9) {
            @Override
            public FieldVisitor visitField(int access, String name, String descriptor, String signature, Object value) {
                seen[0] |= (access & Opcodes.ACC_STATIC) != 0 && descriptor.equals("Ljava/util/Map;");
                return null;
            }

            @Override
            public MethodVisitor visitMethod(int access, String name, String descriptor, String signature,
                                             String[] exceptions) {
                return !name.equals("<init>") ? null : new MethodVisitor(Opcodes.ASM9) {
                    @Override
                    public void visitMethodInsn(int opcode, String owner, String called, String calledDescriptor,
                                                boolean isInterface) {
                        seen[1] |= called.equals("loadOIDsFromCSV");
                    }
                };
            }
        }, ClassReader.SKIP_DEBUG | ClassReader.SKIP_FRAMES);
        return seen[0] && !seen[1];
    }

    /** A hash of the compared code alone: no line numbers, annotations, or methods the speed-up doesn't depend on. */
    private static String fingerprint(Speedup speedup, ClassFileLocator locator) throws Exception {
        MessageDigest digest = MessageDigest.getInstance("SHA-256");
        digest.update(comparedCode(locator.locate(speedup.target()).resolve(), speedup.compared()));
        digest.update(comparedCode(locator.locate(speedup.helper()).resolve(), (access, name) -> true));
        return HexFormat.of().formatHex(digest.digest(), 0, 16);
    }

    private static byte[] comparedCode(byte[] classFile, BiPredicate<Integer, String> compared) {
        ClassWriter code = new ClassWriter(0);
        code.visit(Opcodes.V17, 0, "compared", null, "java/lang/Object", null);
        new ClassReader(classFile).accept(new ClassVisitor(Opcodes.ASM9) {
            @Override
            public MethodVisitor visitMethod(int access, String name, String descriptor, String signature,
                                             String[] exceptions) {
                return compared.test(access, name)
                        ? code.visitMethod(access, name, descriptor, null, exceptions)
                        : null;
            }
        }, ClassReader.SKIP_DEBUG | ClassReader.SKIP_FRAMES);
        code.visitEnd();
        return code.toByteArray();
    }

    // The bodies below are copied into HAPI's methods; they are not called from here.

    /** Uses the fast path's answer when there is one, and runs HAPI's own code when there is not. */
    static final class MatchesAdvice {
        @Advice.OnMethodEnter(skipOn = Advice.OnNonDefaultValue.class)
        static Boolean enter(@Advice.Argument(0) CharSequence text, @Advice.Argument(1) String regex,
                             @Advice.Argument(2) long timeoutMillis) throws TimeoutException {
            return HapiFastPath.matches(text, regex, timeoutMillis);
        }

        @Advice.OnMethodExit
        static void exit(@Advice.Enter Boolean fast, @Advice.Return(readOnly = false) boolean matched) {
            if (fast != null) {
                matched = fast;
            }
        }
    }

    /** Skips parsing the file once a parsed registry is there; ConstructorAdvice then puts it in place. */
    static final class LoadRegistryAdvice {
        @Advice.OnMethodEnter(skipOn = Advice.OnNonDefaultValue.class)
        static Map<Object, Object> enter() {
            return HapiFastPath.oidRegistry();
        }

        @Advice.OnMethodExit
        static void exit(@Advice.Enter Map<Object, Object> shared,
                         @Advice.FieldValue("oidMap") Map<Object, Object> parsed) {
            if (shared == null) {
                HapiFastPath.rememberOidRegistry(parsed);
            }
        }
    }

    static final class ConstructorAdvice {
        @Advice.OnMethodExit
        static void exit(@Advice.FieldValue(value = "oidMap", readOnly = false) Map<Object, Object> registry) {
            Map<Object, Object> shared = HapiFastPath.oidRegistry();
            if (shared != null) {
                registry = shared;
            }
        }
    }
}
