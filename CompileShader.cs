using System;
using System.IO;
using System.Runtime.InteropServices;

public static class CompileShader {
    [DllImport("d3dcompiler_47.dll", CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    static extern int D3DCompile(byte[] src, UIntPtr length, string sourceName, IntPtr defines, IntPtr include,
        string entry, string target, uint flags1, uint flags2, out IntPtr code, out IntPtr errors);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr GetBufferPointer(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate UIntPtr GetBufferSize(IntPtr self);
    static byte[] Blob(IntPtr ptr) {
        IntPtr vtable = Marshal.ReadIntPtr(ptr);
        var getPointer = (GetBufferPointer)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vtable, IntPtr.Size * 3), typeof(GetBufferPointer));
        var getSize = (GetBufferSize)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vtable, IntPtr.Size * 4), typeof(GetBufferSize));
        int len = checked((int)getSize(ptr).ToUInt64());
        byte[] result = new byte[len];
        Marshal.Copy(getPointer(ptr), result, 0, len);
        return result;
    }
    public static void Run(string input, string output) {
        byte[] src = File.ReadAllBytes(input); IntPtr code, errors;
        int hr = D3DCompile(src, (UIntPtr)src.Length, input, IntPtr.Zero, IntPtr.Zero, "main", "ps_3_0", 0, 0, out code, out errors);
        string diagnostics = errors == IntPtr.Zero ? "" : System.Text.Encoding.UTF8.GetString(Blob(errors)).TrimEnd('\0');
        if (errors != IntPtr.Zero) Marshal.Release(errors);
        if (hr < 0) { if (code != IntPtr.Zero) Marshal.Release(code); throw new InvalidOperationException("D3DCompile: " + diagnostics + " HRESULT=" + hr); }
        try { File.WriteAllBytes(output, Blob(code)); } finally { Marshal.Release(code); }
        if (diagnostics.Length > 0) Console.WriteLine(diagnostics);
    }
}
