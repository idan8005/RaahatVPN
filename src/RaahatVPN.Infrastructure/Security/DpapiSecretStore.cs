using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using RaahatVPN.Application.Abstractions;
namespace RaahatVPN.Infrastructure.Security;
public sealed class DpapiSecretStore:ISecretStore
{
    private static readonly byte[] Entropy=Encoding.UTF8.GetBytes("RaahatVPN.UserSecrets.v1");
    private static readonly Regex SafeKey=new(@"^[A-Za-z0-9._-]{1,100}$",RegexOptions.Compiled);
    private readonly IAppPaths _paths;
    public DpapiSecretStore(IAppPaths paths)=>_paths=paths;
    public async Task SetAsync(string key,string secret,CancellationToken cancellationToken=default)
    {
        Validate(key);ArgumentNullException.ThrowIfNull(secret);var plain=Encoding.UTF8.GetBytes(secret);byte[] encrypted;
        try{encrypted=ProtectedData.Protect(plain,Entropy,DataProtectionScope.CurrentUser);}finally{CryptographicOperations.ZeroMemory(plain);}
        var target=SecretPath(key);var temp=_paths.GetSafePath(Path.Combine("Secrets",$"{key}.{Guid.NewGuid():N}.tmp"));
        try{await File.WriteAllBytesAsync(temp,encrypted,cancellationToken).ConfigureAwait(false);File.Move(temp,target,true);}
        finally{CryptographicOperations.ZeroMemory(encrypted);try{if(File.Exists(temp))File.Delete(temp);}catch{}}
    }
    public async Task<string?> GetAsync(string key,CancellationToken cancellationToken=default)
    {
        Validate(key);var path=SecretPath(key);if(!File.Exists(path))return null;
        var encrypted=await File.ReadAllBytesAsync(path,cancellationToken).ConfigureAwait(false);var plain=ProtectedData.Unprotect(encrypted,Entropy,DataProtectionScope.CurrentUser);
        try{return Encoding.UTF8.GetString(plain);}finally{CryptographicOperations.ZeroMemory(plain);CryptographicOperations.ZeroMemory(encrypted);}
    }
    public Task RemoveAsync(string key,CancellationToken cancellationToken=default)
    {cancellationToken.ThrowIfCancellationRequested();Validate(key);var path=SecretPath(key);if(File.Exists(path))File.Delete(path);return Task.CompletedTask;}
    private string SecretPath(string key)=>_paths.GetSafePath(Path.Combine("Secrets",key+".dpapi"));
    private static void Validate(string key){if(string.IsNullOrWhiteSpace(key)||!SafeKey.IsMatch(key))throw new ArgumentException("Invalid secret key.",nameof(key));}
}