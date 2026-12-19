using System.Security.Cryptography;

namespace PlugPlay.Infrastructure.Tenancy;

/// <summary>Generates publishable widget keys.</summary>
public static class PublishableKey
{
    /// <summary>Unambiguous alphabet: no 0/O or 1/l/I, because these keys get read aloud
    /// on support calls and retyped out of documentation.</summary>
    private const string Alphabet = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private const int BodyLength = 24;

    public const string LivePrefix = "pk_live_";

    public const string TestPrefix = "pk_test_";

    /// <summary>Creates a key with roughly 139 bits of entropy. Guessing one is not a
    /// realistic attack, though the origin allow-list is what actually bounds the damage
    /// if a real one leaks.</summary>
    public static string Create(bool live)
    {
        var body = string.Create(BodyLength, live, static (span, _) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
            }
        });

        return (live ? LivePrefix : TestPrefix) + body;
    }

    /// <summary>Cheap shape check so an obviously malformed key is rejected before it
    /// reaches the database.</summary>
    public static bool HasValidShape(string? key) =>
        key is not null
        && key.Length == LivePrefix.Length + BodyLength
        && (key.StartsWith(LivePrefix, StringComparison.Ordinal)
            || key.StartsWith(TestPrefix, StringComparison.Ordinal));
}
