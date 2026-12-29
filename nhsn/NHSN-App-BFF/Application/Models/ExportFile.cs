namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Models;

// A file ready to send to the browser: its bytes, its content type and its name.
public sealed record ExportFile(byte[] Content, string ContentType, string FileName);
