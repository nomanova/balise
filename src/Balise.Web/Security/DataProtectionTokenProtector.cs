using System.Security.Cryptography;
using Balise.Core;
using Balise.Core.Git;
using Microsoft.AspNetCore.DataProtection;

namespace Balise.Web.Security;

public sealed class DataProtectionTokenProtector(IDataProtectionProvider provider) : ITokenProtector
{
    // Keeps the former product name: stored tokens cannot be decrypted under another one.
    private readonly IDataProtector _protector = provider.CreateProtector("Shunt.RepositoryToken");

    public string Protect(string token) => _protector.Protect(token);

    public string Unprotect(string protectedToken)
    {
        try
        {
            return _protector.Unprotect(protectedToken);
        }
        catch (CryptographicException exception)
        {
            throw new GitException("The stored token can no longer be decrypted. Enter it again.", exception);
        }
    }
}
