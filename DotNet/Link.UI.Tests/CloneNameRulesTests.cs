using FluentAssertions;
using Link.UI.Services;
using Xunit;

namespace Link.UI.Tests;

public class CloneNameRulesTests
{
    [Theory]
    [InlineData("Template", "Template")]
    [InlineData("  Template  ", "Template")]
    [InlineData("Template (Copy)", "Template")]
    [InlineData("Template (Copy 2)", "Template")]
    [InlineData("Template (Copy 17)", "Template")]
    [InlineData("Template (copy)", "Template")]
    [InlineData("Template (COPY 3)", "Template")]
    [InlineData("Template(Copy)", "Template")]
    [InlineData("Template ( Copy  4 ) ", "Template")]
    [InlineData("Template (Copy) (Copy)", "Template")]
    [InlineData("Template (Copy 2) (Copy) (Copy 3)", "Template")]
    [InlineData("Template (Copyright)", "Template (Copyright)")]
    [InlineData("Template (Copy two)", "Template (Copy two)")]
    [InlineData("Template (Copy) v2", "Template (Copy) v2")]
    [InlineData("(Copy)", "(Copy)")]
    [InlineData("(Copy) (Copy 2)", "(Copy)")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void BaseName_strips_trailing_copy_suffixes(string? name, string expected)
    {
        CloneNameRules.BaseName(name).Should().Be(expected);
    }

    [Fact]
    public void Cloning_a_base_name_with_no_copies_uses_copy()
    {
        CloneNameRules.NextCloneName("Template", ["Template", "Other (Copy)"]).Should().Be("Template (Copy)");
    }

    [Fact]
    public void Cloning_a_base_name_uses_the_next_copy_number()
    {
        CloneNameRules.NextCloneName("Template", ["Template", "Template (Copy)", "Template (Copy 2)"])
            .Should().Be("Template (Copy 3)");
    }

    [Theory]
    [InlineData("Template (Copy)")]
    [InlineData("Template (Copy 2)")]
    [InlineData("Template (Copy) (Copy)")]
    public void Cloning_a_copy_uses_the_next_copy_number_for_the_base_name(string source)
    {
        var existing = new[] { "Template", "Template (Copy)", "Template (Copy 2)", "Template (Copy) (Copy)" };

        CloneNameRules.NextCloneName(source, existing).Should().Be("Template (Copy 3)");
    }

    [Fact]
    public void Cloning_a_copy_after_the_base_copy_was_removed_reuses_copy()
    {
        CloneNameRules.NextCloneName("Template (Copy 2)", ["Template", "Template (Copy 2)"]).Should().Be("Template (Copy)");
    }

    [Fact]
    public void Gaps_in_numbering_are_filled_with_the_lowest_unused_number()
    {
        var existing = new[] { "Template (Copy)", "Template (Copy 2)", "Template (Copy 4)", "Template (Copy 7)" };

        CloneNameRules.NextCloneName("Template (Copy 7)", existing).Should().Be("Template (Copy 3)");
    }

    [Fact]
    public void Existing_names_collide_regardless_of_case_and_whitespace()
    {
        var existing = new[] { "  template (copy)  ", "TEMPLATE  (COPY 2)", "Template\t(Copy 3)" };

        CloneNameRules.NextCloneName("Template", existing).Should().Be("Template (Copy 4)");
    }

    [Fact]
    public void The_clone_keeps_the_source_base_name_casing_and_trims_whitespace()
    {
        CloneNameRules.NextCloneName("  My Template (copy 5)  ", ["my template (Copy)"]).Should().Be("My Template (Copy 2)");
    }

    [Fact]
    public void Copies_of_a_different_base_name_do_not_count()
    {
        var existing = new[] { "Template 2 (Copy)", "Templates (Copy)", "Other Template (Copy)" };

        CloneNameRules.NextCloneName("Template", existing).Should().Be("Template (Copy)");
    }

    [Fact]
    public void Null_and_blank_existing_names_are_ignored()
    {
        CloneNameRules.NextCloneName("Template", [null, "", "   "]).Should().Be("Template (Copy)");
    }

    [Theory]
    [InlineData("Template(Copy)")]
    [InlineData("Template ( Copy )")]
    [InlineData("Template (Copy )")]
    [InlineData("template(copy)")]
    public void Existing_copy_suffix_spacing_variants_reserve_the_first_copy_number(string existingCopy)
    {
        CloneNameRules.NextCloneName("Template", ["Template", existingCopy]).Should().Be("Template (Copy 2)");
    }

    [Fact]
    public void Existing_numbered_copy_suffix_spacing_variants_reserve_their_copy_number()
    {
        var existing = new[] { "Template", "Template(Copy)", "Template ( Copy  2 )", "Template(Copy 3)" };

        CloneNameRules.NextCloneName("Template(Copy)", existing).Should().Be("Template (Copy 4)");
    }

    [Fact]
    public void Stacked_copy_suffix_spacing_variants_do_not_reserve_a_single_copy_number()
    {
        CloneNameRules.NextCloneName("Template", ["Template", "Template(Copy)(Copy)"]).Should().Be("Template (Copy)");
    }

    [Fact]
    public void A_blank_source_treats_suffix_spacing_variants_as_the_same_copy()
    {
        CloneNameRules.NextCloneName("   ", ["( Copy )"]).Should().Be("(Copy 2)");
    }
    [Fact]
    public void A_blank_source_name_still_gets_a_copy_suffix()
    {
        CloneNameRules.NextCloneName("   ", ["(Copy)"]).Should().Be("(Copy 2)");
    }
}
