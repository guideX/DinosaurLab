namespace DinosaurLab;

public static class Program
{
    [STAThread]
    private static void Main()
    {
        using var game = new DinosaurGame();
        game.Run();
    }
}
