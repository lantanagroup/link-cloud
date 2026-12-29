package com.lantanagroup.link.validation;

import com.lantanagroup.link.validation.hapi.HapiSpeedups;
import org.springframework.boot.Banner;
import org.springframework.boot.SpringApplication;
import org.springframework.boot.autoconfigure.SpringBootApplication;
import org.springframework.scheduling.annotation.EnableScheduling;

import java.time.ZoneOffset;
import java.util.TimeZone;

@SpringBootApplication
@EnableScheduling
public class ValidationApplication {
    public static void main(String[] args) {
        // Before anything reads the clock: every time the service stamps, logs or returns is UTC, on any machine.
        TimeZone.setDefault(TimeZone.getTimeZone(ZoneOffset.UTC));
        // Before anything loads HAPI. Where HAPI differs from what was tested, it is left as shipped.
        HapiSpeedups.install();
        SpringApplication application = new SpringApplication(ValidationApplication.class);
        application.setBannerMode(Banner.Mode.OFF);
        application.run(args);
    }
}
