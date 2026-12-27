using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Shunt.Core;
using Shunt.Core.Git;

namespace Shunt.Web.Security;

public sealed class DataProtectionTokenProtector(IDataProtectionProvider provider) : ITokenProtector
{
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
