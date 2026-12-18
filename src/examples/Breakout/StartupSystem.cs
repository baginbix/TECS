using TECS;
using TECS.Executors;
using TECS.Plugins;
using TECS.Scheduler;
using TECS.Scheduler.Labels;
using TECS.Systems;

namespace Breakout;

public class BreakoutPlugin : IPlugin
{
    public void Build(App app)
    {
        var renderScheduler = new StandardScheduler();
        renderScheduler.SetExecutor(new SingleThreadExecutor());
        app.SetScheduler<PostUpdate>(renderScheduler);
        app.AddState(GameState.MainMenu);
        app.AddSystemOnUpdate(GameState.MainMenu, BreakoutSystems.MainMenuSystem);
        app.AddSystemOnEnter(GameState.Game, BreakoutSystems.StartupSystem);
        app.AddSystemOnUpdate(GameState.Game, BreakoutSystems.MovePaddle);
        app.AddSystemOnUpdate(GameState.Game, BreakoutSystems.MoveBall);
        app.AddSystemOnUpdate(GameState.Game, BreakoutSystems.BallPaddleCollision);
        app.AddSystemOnUpdate(GameState.Game, BreakoutSystems.BallBrickCollision);
        app.AddSystemOnUpdate(GameState.Game, BreakoutSystems.UpdateScore);
        app.AddSystemOnUpdate(GameState.Game, BreakoutSystems.CheckVictory);
        app.AddSystemOnUpdate(GameState.GameOver, BreakoutSystems.GameOverSystem);
        app.AddSystemOnUpdate(GameState.Victory, BreakoutSystems.VictorySystem);
        app.AddSystem<PostUpdate>(BreakoutSystems.DrawSystem);
    }
}
