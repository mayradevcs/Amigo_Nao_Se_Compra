namespace AmigoNcompra.Tests.Infrastructure;

/// <summary>
/// Temporarily overrides process environment variables and restores their previous values on disposal.
/// </summary>
public sealed class EnvironmentScope : IDisposable
{
    private readonly Dictionary<string, string?> _previousValues = new(StringComparer.Ordinal);
    private bool _disposed;

    public EnvironmentScope(IDictionary<string, string?> variables)
    {
        foreach (var (key, value) in variables)
        {
            _previousValues[key] = Environment.GetEnvironmentVariable(key);
            Environment.SetEnvironmentVariable(key, value);
        }
    }

    public EnvironmentScope(params (string Key, string? Value)[] variables)
        : this(variables.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal))
    {
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        foreach (var (key, previousValue) in _previousValues)
        {
            Environment.SetEnvironmentVariable(key, previousValue);
        }

        _disposed = true;
    }
}
