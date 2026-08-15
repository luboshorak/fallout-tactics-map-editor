namespace FTFormats.Mis;

public sealed record MisSection(
    string Name,
    string Version,
    int Offset,
    int Size);
