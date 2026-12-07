namespace MarketPos.BackOffice.Services;

/// <summary>Refuses to start outside Development with placeholder or short secrets.</summary>
public static class SecretGuard
{
    private static readonly string[] Placeholders =
    {
        "change-me", "changeme", "dev-admin-key", "CHANGE-ME"
    };

    public static bool IsWeak(string? value, int minLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length < minLength)
        {
            return true;
        }

        return Placeholders.Any(p => value.Contains(p, StringComparison.OrdinalIgnoreCase));
    }

    public static void EnsureStrong(IHostEnvironment env, params (string Name, string? Value, int MinLength)[] secrets)
    {
        List<string> bad = secrets
            .Where(s => IsWeak(s.Value, s.MinLength))
            .Select(s => $"{s.Name} (min {s.MinLength} chars, no placeholders)")
            .ToList();
        if (bad.Count == 0)
        {
            return;
        }

        string message = "Weak or missing secrets: " + string.Join(", ", bad);
        if (env.IsDevelopment())
        {
            Console.Error.WriteLine("WARNING: " + message);
            return;
        }

        throw new InvalidOperationException(message + ". Set them via environment / .env before starting.");
    }
}
