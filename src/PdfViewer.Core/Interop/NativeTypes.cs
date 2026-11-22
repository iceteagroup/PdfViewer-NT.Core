// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;

namespace PdfEngine.Interop;

// The PDFium structures (fpdfview.h, fpdf_formfill.h, fpdf_save.h). PDFium's "unsigned long" is 32 bits on Windows
// and 64 bits on Linux, macOS, Android and iOS: CULong follows the platform.

[StructLayout(LayoutKind.Sequential)]
internal struct FS_RECTF
{
    public float Left, Top, Right, Bottom;

    public FS_RECTF(float left, float top, float right, float bottom)
    {
        Left = left; Top = top; Right = right; Bottom = bottom;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct FS_SIZEF
{
    public float Width, Height;
}

[StructLayout(LayoutKind.Sequential)]
internal struct FS_POINTF
{
    public float X, Y;

    public FS_POINTF(float x, float y)
    {
        X = x; Y = y;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct FS_MATRIX
{
    public float A, B, C, D, E, F;

    public FS_MATRIX(float a, float b, float c, float d, float e, float f)
    {
        A = a; B = b; C = c; D = d; E = e; F = f;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct FS_QUADPOINTSF
{
    public float X1, Y1, X2, Y2, X3, Y3, X4, Y4;
}

[StructLayout(LayoutKind.Sequential)]
internal struct FPDF_SYSTEMTIME
{
    public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct FPDF_LIBRARY_CONFIG
{
    public int Version;
    public IntPtr UserFontPaths;
    public IntPtr Isolate;
    public uint V8EmbedderSlot;
    public IntPtr Platform;
    public int RendererType;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct FPDF_FILEWRITE
{
    public int Version;
    public IntPtr WriteBlock;
}

/// <summary>FPDF_FORMFILLINFO, version 2 (every member, the XFA ones unused).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FPDF_FORMFILLINFO
{
    public int Version;
    public IntPtr Release;
    public IntPtr FFI_Invalidate;
    public IntPtr FFI_OutputSelectedRect;
    public IntPtr FFI_SetCursor;
    public IntPtr FFI_SetTimer;
    public IntPtr FFI_KillTimer;
    public IntPtr FFI_GetLocalTime;
    public IntPtr FFI_OnChange;
    public IntPtr FFI_GetPage;
    public IntPtr FFI_GetCurrentPage;
    public IntPtr FFI_GetRotation;
    public IntPtr FFI_ExecuteNamedAction;
    public IntPtr FFI_SetTextFieldFocus;
    public IntPtr FFI_DoURIAction;
    public IntPtr FFI_DoGoToAction;
    public IntPtr m_pJsPlatform;
    public int xfa_disabled;
    public IntPtr FFI_DisplayCaret;
    public IntPtr FFI_GetCurrentPageIndex;
    public IntPtr FFI_SetCurrentPage;
    public IntPtr FFI_GotoURL;
    public IntPtr FFI_GetPageViewRect;
    public IntPtr FFI_PageEvent;
    public IntPtr FFI_PopupMenu;
    public IntPtr FFI_OpenFile;
    public IntPtr FFI_EmailTo;
    public IntPtr FFI_UploadTo;
    public IntPtr FFI_GetPlatform;
    public IntPtr FFI_GetLanguage;
    public IntPtr FFI_DownloadFromURL;
    public IntPtr FFI_PostRequestURL;
    public IntPtr FFI_PutRequestURL;
    public IntPtr FFI_OnFocusChange;
    public IntPtr FFI_DoURIActionWithKeyboardModifier;
}

/// <summary>The FPDF_FORMFILLINFO PDFium gets, followed by the GCHandle of its <see cref="PdfForm"/>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FormFillInfoBlock
{
    public FPDF_FORMFILLINFO Info;
    public IntPtr Owner;
}

/// <summary>The FPDF_FILEWRITE PDFium gets when saving, followed by the GCHandle of the destination stream.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FileWriteBlock
{
    public FPDF_FILEWRITE Write;
    public IntPtr Owner;
}

internal static class PdfiumConstants
{
    public const int FPDF_ANNOT = 0x01;
    public const int FPDF_LCD_TEXT = 0x02;
    public const int FPDF_NO_NATIVETEXT = 0x04;
    public const int FPDF_GRAYSCALE = 0x08;
    public const int FPDF_REVERSE_BYTE_ORDER = 0x10;
    public const int FPDF_PRINTING = 0x800;

    public const int FPDFBitmap_BGRA = 4;
    public const int FPDFBitmap_BGRx = 3;

    public const uint FPDF_INCREMENTAL = 1;
    public const uint FPDF_NO_INCREMENTAL = 2;
    public const uint FPDF_REMOVE_SECURITY = 4;

    public const int FPDF_ERR_PASSWORD = 4;

    public const int PDFACTION_GOTO = 1;
    public const int PDFACTION_REMOTEGOTO = 2;
    public const int PDFACTION_URI = 3;
    public const int PDFACTION_LAUNCH = 4;

    public const int FPDF_PAGEOBJ_TEXT = 1;
    public const int FPDF_PAGEOBJ_PATH = 2;
    public const int FPDF_PAGEOBJ_IMAGE = 3;
    public const int FPDF_PAGEOBJ_SHADING = 4;
    public const int FPDF_PAGEOBJ_FORM = 5;

    public const int FPDF_FILLMODE_NONE = 0;
    public const int FPDF_FILLMODE_ALTERNATE = 1;
    public const int FPDF_FILLMODE_WINDING = 2;

    public const int FLAT_NORMALDISPLAY = 0;
    public const int FLAT_PRINT = 1;

    public const int FPDF_MATCHCASE = 0x1;
    public const int FPDF_MATCHWHOLEWORD = 0x2;
    public const int FPDF_CONSECUTIVE = 0x4;

    public const int FPDF_ANNOT_FLAG_HIDDEN = 1 << 1;
    public const int FPDF_ANNOT_FLAG_PRINT = 1 << 2;

    public const int FPDF_FORMFIELD_UNKNOWN = 0;
    public const int FPDF_FORMFIELD_PUSHBUTTON = 1;
    public const int FPDF_FORMFIELD_CHECKBOX = 2;
    public const int FPDF_FORMFIELD_RADIOBUTTON = 3;
    public const int FPDF_FORMFIELD_COMBOBOX = 4;
    public const int FPDF_FORMFIELD_LISTBOX = 5;
    public const int FPDF_FORMFIELD_TEXTFIELD = 6;
    public const int FPDF_FORMFIELD_SIGNATURE = 7;

    // Page and document actions of forms (fpdf_formfill.h).
    public const int FPDFPAGE_AACTION_OPEN = 0;
    public const int FPDFPAGE_AACTION_CLOSE = 1;

    // FORM_On* modifiers (FWL_EVENTFLAG).
    public const int FWL_EVENTFLAG_ShiftKey = 1 << 0;
    public const int FWL_EVENTFLAG_ControlKey = 1 << 1;
    public const int FWL_EVENTFLAG_AltKey = 1 << 2;
    public const int FWL_EVENTFLAG_MetaKey = 1 << 3;
    public const int FWL_EVENTFLAG_LeftButtonDown = 1 << 6;
}
