namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Worksheets;

public sealed record WorksheetText
{
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Sheets { get; init; } =
        new Dictionary<string, IReadOnlyDictionary<string, string>>();
}
