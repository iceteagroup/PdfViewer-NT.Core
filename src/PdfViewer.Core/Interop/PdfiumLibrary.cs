// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace PdfEngine.Interop;

/// <summary>
/// Loads and initializes PDFium once per process, and serializes every call into it (<see cref="Sync"/>).
/// </summary>
public static class PdfiumLibrary
{
    private static readonly object s_initLock = new();
    private static bool s_initialized;

    /// <summary>
    /// The lock every PDFium call is made under. PDFium is single threaded: pages render on a background thread
    /// while the UI thread handles input, so both take this lock.
    /// </summary>
    public static object Sync { get; } = new();

    /// <summary>A path to the PDFium library to load instead of the one of the bblanchon.PDFium packages.</summary>
    public static string? LibraryPath { get; set; } = Environment.GetEnvironmentVariable("PDFVIEWER_PDFIUM");

    /// <summary>Initializes PDFium (called by <see cref="PdfDocument"/>; calling it again does nothing).</summary>
    public static unsafe void EnsureInitialized()
    {
        if (s_initialized)
            return;
        lock (s_initLock)
        {
            if (s_initialized)
                return;
            try
            {
                NativeLibrary.SetDllImportResolver(typeof(PdfiumLibrary).Assembly, Resolve);
            }
            catch (InvalidOperationException)
            {
                // A resolver was set already (by the application, for its own PDFium).
            }
            lock (Sync)
            {
                var config = new FPDF_LIBRARY_CONFIG { Version = 2 };
                PdfiumNative.FPDF_InitLibraryWithConfig(&config);
            }
            s_initialized = true;
        }
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (name != PdfiumNative.Lib)
            return IntPtr.Zero;
        if (!string.IsNullOrEmpty(LibraryPath) && NativeLibrary.TryLoad(LibraryPath, out IntPtr custom))
            return custom;
        if (NativeLibrary.TryLoad(name, assembly, searchPath, out IntPtr handle))
            return handle;
        // The names the bblanchon.PDFium packages give the library on each platform. iOS: the dynamic framework
        // (bblanchon.PDFium.iOS), embedded in the application bundle's Frameworks folder.
        string[] candidates = OperatingSystem.IsWindows() ? ["pdfium.dll"]
            : OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst() ? ["@rpath/pdfium.framework/pdfium", "pdfium.framework/pdfium", "__Internal"]
            : OperatingSystem.IsMacOS() ? ["libpdfium.dylib", "@rpath/libpdfium.dylib"]
            : ["libpdfium.so"];
        foreach (string candidate in candidates)
        {
            if (NativeLibrary.TryLoad(candidate, assembly, searchPath, out handle) || NativeLibrary.TryLoad(candidate, out handle))
                return handle;
        }
        // Portable desktop builds keep the native library in runtimes/<rid>/native.
        string rid = RuntimeInformation.RuntimeIdentifier;
        string file = OperatingSystem.IsWindows() ? "pdfium.dll" : OperatingSystem.IsMacOS() ? "libpdfium.dylib" : "libpdfium.so";
        string arch = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        string os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux";
        foreach (string r in new[] { rid, $"{os}-{arch}", os })
        {
            string path = System.IO.Path.Combine(AppContext.BaseDirectory, "runtimes", r, "native", file);
            if (NativeLibrary.TryLoad(path, out handle))
                return handle;
        }
        return IntPtr.Zero;
    }

    // ---- string helpers: PDFium's "two calls" pattern (the length, then the text) ----

    internal delegate CULong BufferGetter(IntPtr buffer, CULong length);

    /// <summary>Reads a NUL-terminated UTF-16LE string through a function returning its length in bytes.</summary>
    internal static unsafe string GetUtf16(BufferGetter getter)
    {
        ulong length = getter(IntPtr.Zero, new CULong(0)).Value;
        if (length <= 2)
            return string.Empty;
        byte[] buffer = new byte[length];
        fixed (byte* p = buffer)
            getter((IntPtr)p, new CULong((nuint)length));
        int chars = (int)(length / 2);
        string text = Encoding.Unicode.GetString(buffer, 0, (int)length);
        int nul = text.IndexOf('\0');
        return nul >= 0 ? text.Substring(0, nul) : text;
    }

    /// <summary>Reads a NUL-terminated byte string (ASCII/UTF-8) through a function returning its length in bytes.</summary>
    internal static unsafe string GetAscii(BufferGetter getter)
    {
        ulong length = getter(IntPtr.Zero, new CULong(0)).Value;
        if (length <= 1)
            return string.Empty;
        byte[] buffer = new byte[length];
        fixed (byte* p = buffer)
            getter((IntPtr)p, new CULong((nuint)length));
        int end = Array.IndexOf(buffer, (byte)0);
        return Encoding.UTF8.GetString(buffer, 0, end >= 0 ? end : buffer.Length);
    }
}
