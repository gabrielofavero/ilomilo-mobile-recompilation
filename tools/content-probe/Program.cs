using Port.Host;
using Port.Content;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: content-probe <prepared payload directory> <report.json>");
    return 2;
}

var assemblies = new PreparedAssemblies(args[0]);
using var game = new ContentProbeGame(Path.Combine(args[0], "Content"), Path.GetFullPath(args[1]), assemblies);
game.Completed += game.Exit;
game.Run();
return game.Passed ? 0 : 1;
