namespace Balise.Core;

/// <summary>Encrypts access tokens for storage.</summary>
public interface ITokenProtector
{
    string Protect(string token);

    /// <exception cref="Git.GitException">The token cannot be decrypted, for example because the keys were lost.</exception>
    string Unprotect(string protectedToken);
}
