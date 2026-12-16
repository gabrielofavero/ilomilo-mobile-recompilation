namespace Port.Prepare;

public sealed class StartupPackages(string support, string configuration)
{
    public const string MissingXap = "No game XAP found in the app’s Documents folder. Add your ilomilo v1.2.0.0 .xap there, " +
        "then close and reopen ilomilo. You can also choose your XAP and optional texture package below and tap Begin Import.";
    public const string ManualSetup = "Choose your game XAP and any optional texture package, then tap Begin Import.";

    private readonly string selectedXap = Path.Combine(support, ".selected.xap");
    private readonly string selectedDonor = Path.Combine(support, ".selected-donor");

    public string? SelectedXap => File.Exists(selectedXap) ? selectedXap : null;
    public string? SelectedDonor => File.Exists(selectedDonor) ? selectedDonor : null;

    public string DescribeSelections(string message, string? donorName) =>
        message + (SelectedXap is null ? "" : "\n\nGame XAP selected.") +
        (SelectedDonor is null ? "" : $"\n\n{donorName ?? "Texture package"} selected.");

    public string CopyXap(Stream source)
    {
        CopyVerified(source, selectedXap, 32 * 1024 * 1024, file => XapAssemblyImport.Validate(file, configuration));
        return selectedXap;
    }

    public string CopyDonor(Stream source)
    {
        string name = "";
        CopyVerified(source, selectedDonor, EnhancedTextureCatalog.MaxPackageBytes,
            file => name = EnhancedTextures.ValidatePackage(file));
        return name;
    }

    public void ClearXap() => File.Delete(selectedXap);

    public void ClearDonor() => File.Delete(selectedDonor);

    private static void CopyVerified(Stream source, string destination, int maxBytes, Action<FileStream> validate)
    {
        var temporary = destination + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        try
        {
            using (var file = File.Create(temporary))
            {
                var buffer = new byte[128 * 1024];
                int length;
                while ((length = source.Read(buffer)) != 0)
                {
                    if (file.Length + length > maxBytes)
                        throw new InvalidDataException("The selected file is too large for this import.");
                    file.Write(buffer, 0, length);
                }
                file.Position = 0;
                validate(file);
            }
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
