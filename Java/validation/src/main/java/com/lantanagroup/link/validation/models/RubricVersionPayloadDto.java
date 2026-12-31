package com.lantanagroup.link.validation.models;

import com.fasterxml.jackson.annotation.JsonInclude;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.annotation.JsonDeserialize;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.utils.FreeText;
import com.lantanagroup.link.validation.utils.ExactNumberDeserializer;
import jakarta.validation.Valid;
import jakarta.validation.constraints.NotBlank;
import jakarta.validation.constraints.NotEmpty;
import jakarta.validation.constraints.NotNull;
import jakarta.validation.constraints.Pattern;
import jakarta.validation.constraints.Size;
import lombok.AllArgsConstructor;
import lombok.Builder;
import lombok.Getter;
import lombok.NoArgsConstructor;
import lombok.Setter;

import java.util.List;

@Getter
@Setter
@NoArgsConstructor
@AllArgsConstructor
@Builder
@JsonInclude(JsonInclude.Include.NON_NULL)
public class RubricVersionPayloadDto {

    // the limits on the fields a client sets, which the settings tell the client
    public static final int ID_MIN_LENGTH = 3;
    public static final int ID_MAX_LENGTH = 128;
    public static final int DESCRIPTION_MAX_LENGTH = 600;
    public static final int OWNER_MAX_LENGTH = 128;
    public static final int SEMVER_MAX_LENGTH = 32;
    // the form of a rubric id, shared with the id check (N2) so both accept exactly the same ids
    public static final String ID_PATTERN = "^[a-z0-9]+([.-][a-z0-9]+)*$";
    // what ID_PATTERN asks for, in words; check ids and the ids of a combinator's checks follow the same rule
    public static final String ID_RULE =
            "must be lowercase letters/digits in segments separated by '.' or '-' "
                    + "(e.g. piqi.core, bundle-all-dimensions-v1)";
    // the form of a semver as sent; Semver.parse then checks each number fits, and 0.0.0 is refused
    public static final String SEMVER_PATTERN = "^\\d+\\.\\d+\\.\\d+$";

    // max sizes mirror the rubric / rubric_version column widths so oversized values fail
    // with a 400 here instead of a SQL truncation error at insert time
    @NotBlank
    @Size(min = ID_MIN_LENGTH, max = ID_MAX_LENGTH)
    @Pattern(regexp = ID_PATTERN, message = ID_RULE)
    private String id;

    @NotBlank
    @Size(max = SEMVER_MAX_LENGTH, message = "must be at most 32 characters")
    @Pattern(regexp = SEMVER_PATTERN,
            message = "must be a semantic version like 1.2.0 (MAJOR.MINOR.PATCH, no pre-release tag)")
    private String semver;

    @Size(max = DESCRIPTION_MAX_LENGTH)
    private String description;

    @Size(max = OWNER_MAX_LENGTH)
    private String owner;

    @NotEmpty
    private List<PiqiDimension> dimensions;

    private JsonNode applicableContext;

    @NotNull
    @JsonDeserialize(using = ExactNumberDeserializer.class)
    private JsonNode scoringPolicy;

    @Valid
    @NotEmpty
    private List<CheckDto> checks;

    // description and owner are kept as FreeText.clean leaves them, from the moment they are read, so the length
    // check, the stored definition, its checksum and the columns (the description's is named title) all see the same
    // text. A description or owner that is only white space is the same as none: the rubric is then described by
    // its id.

    public void setDescription(String description) {
        this.description = FreeText.clean(description);
    }

    public void setOwner(String owner) {
        this.owner = FreeText.clean(owner);
    }
}
