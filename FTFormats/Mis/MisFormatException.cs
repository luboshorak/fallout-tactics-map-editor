namespace FTFormats.Mis;

public sealed class MisFormatException : IOException
{
    public MisFormatException(string message)
        : base(message)
    {
    }

    public MisFormatException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
