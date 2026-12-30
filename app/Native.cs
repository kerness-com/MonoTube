using System.Runtime.InteropServices;

namespace MonoTube;

internal static class Native
{
    [DllImport("monotube_core", CallingConvention = CallingConvention.Cdecl)]
    internal static extern uint monotube_abi();

    [DllImport("monotube_core", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int monotube_probe(byte[] data, nuint len);

    [DllImport("libmpv-2", CallingConvention = CallingConvention.Cdecl)]
    internal static extern uint mpv_client_api_version();
}
