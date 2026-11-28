using Port.Host;

if (args.Length < 2 || args.Length > 3)
{
    Console.Error.WriteLine("Usage: game-runner <prepared content payload> <log file> [presentation output basename]");
    return 2;
}

try
{
    var savePath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1]))!, "Saves");
    using var session = new OriginalGameSession(args[0], args[1], savePath, desktop: true,
        probeOutput: args.Length == 3 ? args[2] : null);
    session.Run();
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    return 1;
}
