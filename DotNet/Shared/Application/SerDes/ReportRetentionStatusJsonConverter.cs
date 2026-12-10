using System.Text.Json;
using System.Text.Json.Serialization;
using LantanaGroup.Link.Shared.Application.Enums;

namespace LantanaGroup.Link.Shared.Application.SerDes;

/// <summary>
/// Writes a <see cref="ReportRetentionStatus"/> by name, and reads a value this build does not know as
/// <see cref="ReportRetentionStatus.None"/>.
/// </summary>
/// <remarks>
/// The stock string converter throws on a name it does not know, so one report carrying a status added by a
/// newer Report would fail the whole list it is returned in. A status this build cannot name cannot be one
/// it has to act on, and a Report that predates the field sends none at all.
/// </remarks>
public sealed class ReportRetentionStatusJsonConverter : JsonConverter<ReportRetentionStatus>
{
    /// <summary>
    /// A JSON null is read as <see cref="ReportRetentionStatus.None"/> rather than refused.
    /// </summary>
    public override bool HandleNull => true;

    public override ReportRetentionStatus Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return FromName(reader.GetString());
            case JsonTokenType.Number:
                return reader.TryGetInt32(out var number) ? FromNumber(number) : ReportRetentionStatus.None;
            case JsonTokenType.StartObject:
            case JsonTokenType.StartArray:
                // Not a status. Step over it so the rest of the document still reads. TrySkip, not Skip: Skip
                // throws while a response is still arriving, and the whole value is already buffered here.
                reader.TrySkip();
                return ReportRetentionStatus.None;
            default:
                // null, true or false: one token, nothing to step over.
                return ReportRetentionStatus.None;
        }
    }

    public override void Write(Utf8JsonWriter writer, ReportRetentionStatus value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Enum.IsDefined(value) ? value.ToString() : nameof(ReportRetentionStatus.None));

    /// <summary>
    /// The status with this name, whatever its case, or <see cref="ReportRetentionStatus.None"/>.
    /// </summary>
    public static ReportRetentionStatus FromName(string? name) =>
        Enum.TryParse<ReportRetentionStatus>(name, ignoreCase: true, out var status) && Enum.IsDefined(status)
            ? status
            : ReportRetentionStatus.None;

    /// <summary>
    /// The status with this number, or <see cref="ReportRetentionStatus.None"/>.
    /// </summary>
    public static ReportRetentionStatus FromNumber(int number) =>
        Enum.IsDefined((ReportRetentionStatus)number) ? (ReportRetentionStatus)number : ReportRetentionStatus.None;
}
