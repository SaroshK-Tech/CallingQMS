using System;
using System.Runtime.InteropServices;

namespace EqmsKiosk
{
    /// <summary>Sends raw ESC/POS bytes straight through the Windows spooler.</summary>
    internal static class RawPrinterHelper
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DOC_INFO_1
        {
            [MarshalAs(UnmanagedType.LPWStr)]
            public string pDocName;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string pOutputFile;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string pDatatype;
        }

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool OpenPrinter(string printerName, out IntPtr printerHandle, IntPtr printerDefaults);

        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool ClosePrinter(IntPtr printerHandle);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool StartDocPrinter(IntPtr printerHandle, int level, ref DOC_INFO_1 docInfo);

        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool EndDocPrinter(IntPtr printerHandle);

        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool StartPagePrinter(IntPtr printerHandle);

        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool EndPagePrinter(IntPtr printerHandle);

        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool WritePrinter(IntPtr printerHandle, IntPtr bytes, int count, out int written);

        public static void SendBytes(string printerName, byte[] bytes)
        {
            if (string.IsNullOrEmpty(printerName))
            {
                throw new ArgumentException("No printer name supplied.", "printerName");
            }
            if (bytes == null || bytes.Length == 0)
            {
                return;
            }

            IntPtr printer = IntPtr.Zero;
            IntPtr unmanaged = IntPtr.Zero;
            if (!OpenPrinter(printerName, out printer, IntPtr.Zero))
            {
                throw new InvalidOperationException("Cannot open printer \"" + printerName + "\" (error " + Marshal.GetLastWin32Error() + ").");
            }

            try
            {
                DOC_INFO_1 info = new DOC_INFO_1();
                info.pDocName = "EQMS Ticket";
                info.pDatatype = "RAW";

                if (!StartDocPrinter(printer, 1, ref info))
                {
                    throw new InvalidOperationException("Cannot start print job (error " + Marshal.GetLastWin32Error() + ").");
                }
                try
                {
                    if (!StartPagePrinter(printer))
                    {
                        throw new InvalidOperationException("Cannot start print page (error " + Marshal.GetLastWin32Error() + ").");
                    }
                    try
                    {
                        unmanaged = Marshal.AllocCoTaskMem(bytes.Length);
                        Marshal.Copy(bytes, 0, unmanaged, bytes.Length);
                        int written;
                        if (!WritePrinter(printer, unmanaged, bytes.Length, out written))
                        {
                            throw new InvalidOperationException("Cannot write to printer (error " + Marshal.GetLastWin32Error() + ").");
                        }
                    }
                    finally
                    {
                        EndPagePrinter(printer);
                    }
                }
                finally
                {
                    EndDocPrinter(printer);
                }
            }
            finally
            {
                if (unmanaged != IntPtr.Zero)
                {
                    Marshal.FreeCoTaskMem(unmanaged);
                }
                ClosePrinter(printer);
            }
        }
    }
}
