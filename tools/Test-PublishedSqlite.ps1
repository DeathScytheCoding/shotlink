param(
    [Parameter(Mandatory)][string] $Candidate,
    [version] $MinimumVersion = '3.55.0'
)

$ErrorActionPreference = 'Stop'
$library = (Resolve-Path -LiteralPath (Join-Path $Candidate 'e_sqlite3.dll')).Path
if (-not ('ShotlinkReleaseSqliteProbe' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class ShotlinkReleaseSqliteProbe
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr Version();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string name, out IntPtr db);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Exec(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql,
        IntPtr callback, IntPtr context, out IntPtr error);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Close(IntPtr db);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Free(IntPtr memory);

    private static T Function<T>(IntPtr handle, string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(handle, name));

    public static string Check(string path)
    {
        var handle = NativeLibrary.Load(path);
        try
        {
            var version = Marshal.PtrToStringUTF8(Function<Version>(handle, "sqlite3_libversion")());
            var open = Function<Open>(handle, "sqlite3_open");
            var exec = Function<Exec>(handle, "sqlite3_exec");
            var close = Function<Close>(handle, "sqlite3_close");
            var free = Function<Free>(handle, "sqlite3_free");
            int result = open(":memory:", out var db);
            try
            {
                if (result != 0) throw new InvalidOperationException("SQLite open failed: " + result);
                result = exec(db, "CREATE TABLE probe(value INTEGER); INSERT INTO probe VALUES (42);",
                    IntPtr.Zero, IntPtr.Zero, out var error);
                if (error != IntPtr.Zero) free(error);
                if (result != 0) throw new InvalidOperationException("SQLite write failed: " + result);
            }
            finally
            {
                if (db != IntPtr.Zero && close(db) != 0)
                    throw new InvalidOperationException("SQLite close failed.");
            }
            return version ?? throw new InvalidOperationException("SQLite version was unavailable.");
        }
        finally { NativeLibrary.Free(handle); }
    }
}
'@
}

$actual = [version][ShotlinkReleaseSqliteProbe]::Check($library)
if ($actual -lt $MinimumVersion) { throw "Published SQLite $actual is below $MinimumVersion." }
Write-Output "Published SQLite $actual passed the in-memory write check."
