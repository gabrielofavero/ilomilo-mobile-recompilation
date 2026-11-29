using System.Runtime.InteropServices;

namespace Port.IosGame;

internal static class IosImportAudio
{
    public static void ConvertMusic(string source, string destination) =>
        Check(ConvertWma(source, destination), source, destination, "AAC");

    public static void ConvertDonorMusic(string source, string destination) =>
        Check(ConvertDonorWav(source, destination), source, destination, "Apple Lossless");

    public static void ConvertDonorEffect(string source, string destination) =>
        Check(ConvertEffectWav(source, destination), source, destination, "PCM");

    private static void Check(int status, string source, string destination, string format)
    {
        if (status != 0 || new FileInfo(destination).Length == 0)
            throw new InvalidDataException($"Could not convert {Path.GetFileName(source)} to {format} (status {status}).");
    }

    [DllImport("__Internal", EntryPoint = "ilomilo_convert_wma")]
    private static extern int ConvertWma([MarshalAs(UnmanagedType.LPUTF8Str)] string source,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string destination);

    [DllImport("__Internal", EntryPoint = "ilomilo_convert_donor_wav")]
    private static extern int ConvertDonorWav([MarshalAs(UnmanagedType.LPUTF8Str)] string source,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string destination);

    [DllImport("__Internal", EntryPoint = "ilomilo_convert_effect_wav")]
    private static extern int ConvertEffectWav([MarshalAs(UnmanagedType.LPUTF8Str)] string source,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string destination);
}
