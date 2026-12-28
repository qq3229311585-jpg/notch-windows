using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Notch.Platform;

/// Windows 的凭据管理器，里面看到的名字是「Notch/名字」。
public sealed unsafe partial class WindowsSecrets : ISecrets
{
    private const uint Generic = 1, ThisMachine = 2;
    private const int NotFound = 1168;

    [StructLayout(LayoutKind.Sequential)]
    private struct Credential
    {
        public uint Flags, Type;
        public nint TargetName, Comment;
        public long LastWritten;
        public uint BlobSize;
        public byte* Blob;
        public uint Persist, AttributeCount;
        public nint Attributes, TargetAlias, UserName;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "CredWriteW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CredWrite(Credential* credential, uint flags);
    [LibraryImport("advapi32.dll", EntryPoint = "CredReadW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CredRead(string target, uint type, uint flags, out Credential* credential);
    [LibraryImport("advapi32.dll", EntryPoint = "CredDeleteW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CredDelete(string target, uint type, uint flags);
    [LibraryImport("advapi32.dll")] private static partial void CredFree(void* buffer);

    private static string Target(string name) => "Notch/" + name;

    public string? Read(string name)
    {
        if (!CredRead(Target(name), Generic, 0, out var found)) return null;
        var value = Encoding.UTF8.GetString(found->Blob, (int)found->BlobSize);
        CredFree(found);
        return value;
    }

    public void Write(string name, string? value)
    {
        if (value is null)
        {
            if (!CredDelete(Target(name), Generic, 0) && Marshal.GetLastPInvokeError() != NotFound) Fail();
            return;
        }
        var bytes = Encoding.UTF8.GetBytes(value);
        fixed (char* target = Target(name), user = name)
        fixed (byte* blob = bytes)
        {
            var credential = new Credential
            {
                Type = Generic, TargetName = (nint)target, UserName = (nint)user,
                Blob = blob, BlobSize = (uint)bytes.Length, Persist = ThisMachine,
            };
            if (!CredWrite(&credential, 0)) Fail();
        }
    }

    private static void Fail() => throw new IOException($"凭据管理器出错 {new Win32Exception(Marshal.GetLastPInvokeError()).NativeErrorCode}");
}
