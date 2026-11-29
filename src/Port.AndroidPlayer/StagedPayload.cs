namespace Port.AndroidPlayer;

internal static class StagedPayload
{
    public static bool TryOpen(string files, out string directory, out string fingerprint, out string message)
    {
        var versions = Path.Combine(files, "GamePayload");
        var marker = Path.Combine(versions, "current");
        directory = string.Empty;
        fingerprint = File.Exists(marker) ? File.ReadAllText(marker).Trim() : string.Empty;
        message = "Stage the matching Android payload, then tap Retry.";
        if (fingerprint.Length != 64 || !fingerprint.All(char.IsAsciiHexDigitLower))
            return false;

        directory = Path.Combine(versions, fingerprint);
        if (!File.Exists(Path.Combine(directory, "WPGame.dll")) ||
            !File.Exists(Path.Combine(directory, "IloMilo.dll")) ||
            !File.Exists(Path.Combine(directory, "SkinnedModel.dll")) ||
            !File.Exists(Path.Combine(directory, "Content", "audio", "title.m4a")))
            return false;

        return true;
    }
}
