using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using TECS;

namespace Breakout;

public class Game1 : Game
{
    private GraphicsDeviceManager _graphics;
    private SpriteBatch _spriteBatch;
    private App app;

    public Game1()
    {
        _graphics = new GraphicsDeviceManager(this);
        Content.RootDirectory = "Content";
        IsMouseVisible = true;
        app = new App();
        app.AddPlugin<BreakoutPlugin>();
    }

    protected override void Initialize()
    {
        // TODO: Add your initialization logic here

        base.Initialize();
    }

    protected override void LoadContent()
    {
        _spriteBatch = new SpriteBatch(GraphicsDevice);
        Texture2D pixel = new  Texture2D(GraphicsDevice, 1, 1, false, SurfaceFormat.Color);
        pixel.SetData([Color.White]);
        Assets assets = new Assets();
        assets.RegisterTexture("pixel",pixel);
        app.AddResource(assets);
        app.AddResource(new Graphics
        {
            spriteBatch = _spriteBatch,
            device = GraphicsDevice
        });
        app.AddResource(new Score());

        // TODO: use this.Content to load your game content here
    }

    protected override void Update(GameTime gameTime)
    {
        if (GamePad.GetState(PlayerIndex.One).Buttons.Back == ButtonState.Pressed ||
            Keyboard.GetState().IsKeyDown(Keys.Escape))
            Exit();

        // TODO: Add your update logic here
        app.Run();

        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {

        // TODO: Add your drawing code here

        base.Draw(gameTime);
    }
}