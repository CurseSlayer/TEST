using Brutal.GlfwApi;
using Milsim.Core;

namespace Milsim;

/// <summary>
/// Entry point. GLFW is the only library-wide state: it is initialised here and terminated even
/// if the game throws. Everything else (window, GL objects, physics world) is owned by
/// <see cref="Game.Run"/> and disposed before <see cref="Glfw.Terminate"/> runs.
/// </summary>
public static class Program
{
    public static int Main()
    {
        if (!Glfw.Init())
        {
            var errorCode = Glfw.GetError(out var errorMessage);
            throw new InvalidOperationException($"Failed to initialize GLFW: {errorCode}, {errorMessage}");
        }

        try
        {
            Game.Run();
        }
        finally
        {
            Glfw.Terminate();
        }

        return 0;
    }
}
