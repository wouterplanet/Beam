using System.Runtime.InteropServices;
using System.Text;
using Beam.Core.Cloud;
using Beam.Core.Platform;
using Beam.Infrastructure.Native;

namespace Beam.Infrastructure.Security;

/// <summary>
/// Secrets in Windows Credential Manager (SEC-03), protected by DPAPI for the current user.
/// All Beam credentials use the "Beam:" target prefix so uninstall cleanup can remove them.
/// </summary>
public sealed unsafe class WindowsCredentialStore : ICredentialStore
{
    private readonly string _prefix;

    public WindowsCredentialStore()
        : this(CredentialNames.Prefix)
    {
    }

    /// <summary>A custom prefix isolates tests from real credentials.</summary>
    public WindowsCredentialStore(string prefix)
    {
        _prefix = prefix;
    }

    public string? Read(string name)
    {
        if (!Win32.CredRead(Target(name), Win32.CRED_TYPE_GENERIC, 0, out var credential))
        {
            return null;
        }

        try
        {
            return credential->CredentialBlobSize == 0
                ? string.Empty
                : Encoding.Unicode.GetString(credential->CredentialBlob, (int)credential->CredentialBlobSize);
        }
        finally
        {
            Win32.CredFree(credential);
        }
    }

    public void Write(string name, string secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        var blob = Encoding.Unicode.GetBytes(secret);
        try
        {
            fixed (char* target = Target(name))
            fixed (char* user = "Beam")
            fixed (byte* data = blob)
            {
                var credential = new CREDENTIALW
                {
                    Type = Win32.CRED_TYPE_GENERIC,
                    TargetName = target,
                    UserName = user,
                    CredentialBlob = data,
                    CredentialBlobSize = (uint)blob.Length,
                    Persist = Win32.CRED_PERSIST_LOCAL_MACHINE,
                };
                if (!Win32.CredWrite(&credential, 0))
                {
                    throw new InvalidOperationException($"Could not store the credential (error {Marshal.GetLastPInvokeError()}).");
                }
            }
        }
        finally
        {
            Array.Clear(blob);
        }
    }

    public void Delete(string name) => Win32.CredDelete(Target(name), Win32.CRED_TYPE_GENERIC, 0);

    public int DeleteAll()
    {
        if (!Win32.CredEnumerate(_prefix + "*", 0, out var count, out var list))
        {
            return 0;
        }

        var targets = new List<string>();
        try
        {
            for (var i = 0; i < count; i++)
            {
                targets.Add(new string(list[i]->TargetName));
            }
        }
        finally
        {
            Win32.CredFree(list);
        }

        var deleted = 0;
        foreach (var target in targets.Where(t => t.StartsWith(_prefix, StringComparison.Ordinal)))
        {
            if (Win32.CredDelete(target, Win32.CRED_TYPE_GENERIC, 0))
            {
                deleted++;
            }
        }

        return deleted;
    }

    private string Target(string name)
    {
        var bare = name.StartsWith(CredentialNames.Prefix, StringComparison.Ordinal) ? name[CredentialNames.Prefix.Length..] : name;
        return _prefix + bare;
    }
}
