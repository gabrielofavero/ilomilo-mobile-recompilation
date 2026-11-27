using Port.Smoke;

try
{
    using var game = new SmokeGame(SmokeOptions.Parse(args), static game => game.Exit());
    game.Run();
    return game.ValidationFailed ? 1 : 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    return 1;
}
