using System.Security.Cryptography;

namespace PlugPlay.Domain.Scheduling;

/// <summary>The token in the "manage your booking" link emailed to a customer.</summary>
/// <remarks>
/// A customer has no account, so this token is the only thing proving they are the person
/// who made the booking. It is therefore the credential, and is generated from a
/// cryptographic RNG rather than from the booking id, which is sequential enough in UUIDv7
/// form that neighbouring bookings would be guessable from one another.
/// </remarks>
public static class ManageToken
{
    /// <summary>32 characters of base32-style alphabet, about 160 bits. Long enough that
    /// enumeration is pointless, short enough to survive being pasted into an email client
    /// that wraps long URLs.</summary>
    private const string Alphabet = "abcdefghijkmnopqrstuvwxyz23456789";

    private const int Length = 32;

    public static string Create() =>
        string.Create(Length, 0, static (span, _) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
            }
        });
}
