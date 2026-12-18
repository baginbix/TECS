using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using src.examples;
using TECS;
using TECS.Commands;
using TECS.Event;
using TECS.Query;
using TECS.Resources;
using TECS.Systems;
using static src.examples.HelperFunctions;

namespace Breakout;

public static class BreakoutSystems
{
    [System]
    public static void StartupSystem(
        Query<DrawQuery> oldEntities,
        CommandBuffer cmd,
        Res<Assets> assetsRes,
        Res<Score> scoreRes
    )
    {
        foreach (var entity in oldEntities)
        {
            cmd.DestroyEntity(entity.entity);
        }

        scoreRes.Value.Value = 0;

        int blockRows = 5;
        int blockCols = 8;
        int blockWidth = 80;
        int blockHeight = 24;
        int spacing = 12;
        int startX = 40;
        int startY = 20;

        var assets = assetsRes.Value;
        var pixel = assets.GetTexture("pixel");

        for (int i = 0; i < blockRows; i++)
        {
            for (int j = 0; j < blockCols; j++)
            {
                var x = startX + (j * (blockWidth + spacing));
                var y = startY + (i * (blockHeight + spacing));

                cmd.SpawnEntity()
                    .With(new Position(new Vector2(x, y)))
                    .With(new Hitbox(blockWidth, blockHeight))
                    .With(
                        new Sprite(pixel, Color.BlanchedAlmond, new Point(blockWidth, blockHeight))
                    )
                    .With(new BlockMarker());
            }
        }

        // The Paddle
        cmd.SpawnEntity()
            .With(new PlayerMarker())
            .With(new Position(new Vector2(300, 400)))
            .With(new Hitbox(100, 20))
            .With(new Sprite(pixel, Color.Green, new Point(100, 20)));

        // Ball
        cmd.SpawnEntity()
            .With(new BallMarker())
            .With(new Position(new Vector2(350, 350)))
            .With(new Velocity(new Vector2(0, 1)))
            .With(new Hitbox(20, 20))
            .With(new Sprite(pixel, Color.Red, new Point(20, 20)));
    }

    [System]
    public static void MainMenuSystem(Res<StateManager<GameState>> stateRes)
    {
        if (Keyboard.GetState().IsKeyDown(Keys.Space))
        {
            stateRes.Value.SetState(GameState.Game);
        }
    }

    [System]
    public static void GameOverSystem(Res<StateManager<GameState>> stateRes)
    {
        if (Keyboard.GetState().IsKeyDown(Keys.Space))
        {
            stateRes.Value.SetState(GameState.Game);
        }
    }

    [System]
    public static void VictorySystem(Res<StateManager<GameState>> stateRes)
    {
        if (Keyboard.GetState().IsKeyDown(Keys.Space))
        {
            stateRes.Value.SetState(GameState.Game);
        }
    }

    [System]
    public static void MovePaddle(Query<PaddleQuery> query)
    {
        var result = query.Single();
        if (result.IsError)
        {
            return;
        }
        var paddle = result.Unwrap();
        const int speed = 5;
        KeyboardState kstate = Keyboard.GetState();
        var velocity = new Vector2();

        if (kstate.IsKeyDown(Keys.A))
            velocity.X = -speed;
        else if (kstate.IsKeyDown(Keys.D))
            velocity.X = speed;

        // Because paddle is a ref struct returning refs, this mutates memory directly!
        paddle.pos.position += velocity;
    }

    [System]
    public static void MoveBall(Query<BallQuery> query, Res<StateManager<GameState>> stateRes)
    {
        var result = query.Single();
        if (result.IsError)
        {
            return;
        }
        var ball = result.Unwrap();
        const float ballSpeed = 4;
        const float screenHeight = 480;
        ball.pos.position += ball.vel.velocity * ballSpeed;

        if (ball.pos.position.Y >= screenHeight)
        {
            ball.pos.position = new Vector2(
                (800 - ball.hitbox.width) / 2f,
                (screenHeight - ball.hitbox.heights) / 2f
            );

            var angle = MathF.PI + Random.Shared.NextSingle() * MathF.PI;
            ball.vel.velocity = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            stateRes.Value.SetState(GameState.GameOver);
            return;
        }

        // Check for window borders
        if (ball.pos.position.X <= 0)
        {
            ball.vel.velocity *= new Vector2(-1, 1);
            ball.pos.position = new Vector2(0, ball.pos.position.Y);
        }
        else if (ball.pos.position.X >= 780)
        {
            ball.vel.velocity *= new Vector2(-1, 1);
            ball.pos.position = new Vector2(780, ball.pos.position.Y);
        }

        if (ball.pos.position.Y <= 0)
        {
            ball.vel.velocity *= new Vector2(1, -1);
            ball.pos.position = new Vector2(ball.pos.position.X, 0);
        }

        Console.WriteLine(
            $"Ball velocity: x:{Math.Abs(ball.vel.velocity.X)}, y:{Math.Abs(ball.vel.velocity.Y)}"
        );
    }

    [System]
    public static void BallPaddleCollision(
        Query<BallQuery> ballQuery,
        Query<PaddleQuery> paddleQuery
    )
    {
        var ballResult = ballQuery.Single();
        var paddleResult = paddleQuery.Single();

        if (ballResult.IsError || paddleResult.IsError)
        {
            return;
        }
        var ball = ballResult.Unwrap();
        var paddle = paddleResult.Unwrap();
        Rectangle ballRec = new(
            ball.pos.position.ToPoint(),
            new(ball.hitbox.width, ball.hitbox.heights)
        );
        Rectangle paddleRec = new(
            paddle.pos.position.ToPoint(),
            new(paddle.hitbox.width, paddle.hitbox.heights)
        );

        if (ballRec.Intersects(paddleRec))
        {
            var direction = (ballRec.Center - paddleRec.Center).ToVector2();
            direction.Normalize();
            ball.vel.velocity = direction;
        }
    }

    [System]
    public static void BallBrickCollision(
        Query<BallQuery> ballQuery,
        Query<BlockQuery> blocksQuery,
        CommandBuffer cmd,
        EventWriter<BlockBreakEvent> events
    )
    {
        var ballResult = ballQuery.Single();
        if (ballResult.IsError)
        {
            return;
        }
        var ball = ballResult.Unwrap();
        Rectangle ballRec = new(
            ball.pos.position.ToPoint(),
            new(ball.hitbox.width, ball.hitbox.heights)
        );

        // Thanks to duck-typing on the ref struct enumerator, standard foreach just works!
        foreach (var block in blocksQuery)
        {
            Rectangle blockRec = new(
                block.pos.position.ToPoint(),
                new(block.hitbox.width, block.hitbox.heights)
            );
            var collision = GetCollisionSide(ballRec, blockRec);

            if (collision != CollisionSide.None)
            {
                // 1. Destroy the brick using the extracted entity
                cmd.DestroyEntity(block.entity);
                events.Send(new BlockBreakEvent());

                // 2. Calculate the new velocity
                ball.vel.velocity = collision switch
                {
                    CollisionSide.Top or CollisionSide.Bottom => new(
                        ball.vel.velocity.X,
                        -ball.vel.velocity.Y
                    ),
                    CollisionSide.Left or CollisionSide.Right => new(
                        -ball.vel.velocity.X,
                        ball.vel.velocity.Y
                    ),
                    _ => ball.vel.velocity,
                };
            }
        }
    }

    [System]
    public static void UpdateScore(EventReader<BlockBreakEvent> events, Res<Score> scoreRes)
    {
        foreach (var _ in events.Read())
        {
            scoreRes.Value.Value++;
        }
    }

    [System]
    public static void CheckVictory(
        Query<BlockQuery> blocksQuery,
        Res<StateManager<GameState>> stateRes
    )
    {
        foreach (var _ in blocksQuery)
        {
            return;
        }

        stateRes.Value.SetState(GameState.Victory);
    }

    [System]
    public static void DrawSystem(
        Query<DrawQuery> query,
        Res<Graphics> graphicsRes,
        Res<Assets> assetsRes,
        Res<Score> scoreRes,
        Res<StateManager<GameState>> stateRes
    )
    {
        var device = graphicsRes.Value;
        device.device.Clear(Color.Black);
        device.spriteBatch.Begin();

        if (stateRes.Value.CurrentState == GameState.Game)
        {
            foreach (var draw in query)
            {
                var rec = new Rectangle(
                    draw.pos.position.ToPoint(),
                    new Point(draw.hitbox.width, draw.hitbox.heights)
                );
                device.spriteBatch.Draw(draw.sprite.texture, rec, draw.sprite.color);
            }

            DrawScore(
                device.spriteBatch,
                assetsRes.Value.GetTexture("pixel"),
                scoreRes.Value.Value,
                400,
                370
            );
        }
        else
        {
            DrawMenu(
                device.spriteBatch,
                assetsRes.Value.GetTexture("pixel"),
                stateRes.Value.CurrentState
            );
        }

        device.spriteBatch.End();
    }

    private static void DrawScore(
        SpriteBatch spriteBatch,
        Texture2D pixel,
        int score,
        float centerX,
        float y
    )
    {
        const int scale = 3;
        const int digitWidth = 5;
        const int digitHeight = 7;
        const int spacing = 3;
        string scoreText = score.ToString();
        float scoreWidth = scoreText.Length * (digitWidth * scale + spacing) - spacing;
        float startX = centerX - scoreWidth / 2f;

        for (int digitIndex = 0; digitIndex < scoreText.Length; digitIndex++)
        {
            string[] rows = DigitPatterns[scoreText[digitIndex] - '0'];
            for (int row = 0; row < digitHeight; row++)
            {
                for (int column = 0; column < digitWidth; column++)
                {
                    if (rows[row][column] == '1')
                    {
                        spriteBatch.Draw(
                            pixel,
                            new Rectangle(
                                (int)startX
                                    + digitIndex * (digitWidth * scale + spacing)
                                    + column * scale,
                                (int)y + row * scale,
                                scale,
                                scale
                            ),
                            Color.White
                        );
                    }
                }
            }
        }
    }

    private static void DrawMenu(SpriteBatch spriteBatch, Texture2D pixel, GameState state)
    {
        string title;
        string prompt;
        switch (state)
        {
            case GameState.MainMenu:
                title = "BREAKOUT";
                prompt = "PRESS SPACE TO START";
                break;
            case GameState.GameOver:
                title = "GAME OVER";
                prompt = "PRESS SPACE TO RESTART";
                break;
            default:
                title = "VICTORY";
                prompt = "PRESS SPACE TO PLAY AGAIN";
                break;
        }

        DrawText(spriteBatch, pixel, title, 400, 190, 5, Color.White);
        DrawText(spriteBatch, pixel, prompt, 400, 260, 3, Color.White);
        DrawText(spriteBatch, pixel, "PRESS ESC TO QUIT", 400, 300, 3, Color.White);
    }

    private static void DrawText(
        SpriteBatch spriteBatch,
        Texture2D pixel,
        string text,
        float centerX,
        float y,
        int scale,
        Color color
    )
    {
        const int glyphWidth = 5;
        const int spacing = 1;
        int advance = (glyphWidth + spacing) * scale;
        float startX = centerX - (text.Length * advance - spacing * scale) / 2f;

        for (int characterIndex = 0; characterIndex < text.Length; characterIndex++)
        {
            string[] glyph = GetGlyph(text[characterIndex]);
            if (glyph is null)
            {
                continue;
            }

            for (int row = 0; row < glyph.Length; row++)
            {
                for (int column = 0; column < glyphWidth; column++)
                {
                    if (glyph[row][column] == '1')
                    {
                        spriteBatch.Draw(
                            pixel,
                            new Rectangle(
                                (int)startX + characterIndex * advance + column * scale,
                                (int)y + row * scale,
                                scale,
                                scale
                            ),
                            color
                        );
                    }
                }
            }
        }
    }

    private static string[] GetGlyph(char character) =>
        character switch
        {
            'A' => ["01110", "10001", "10001", "11111", "10001", "10001", "10001"],
            'B' => ["11110", "10001", "10001", "11110", "10001", "10001", "11110"],
            'C' => ["01111", "10000", "10000", "10000", "10000", "10000", "01111"],
            'E' => ["11111", "10000", "10000", "11110", "10000", "10000", "11111"],
            'G' => ["01111", "10000", "10000", "10111", "10001", "10001", "01111"],
            'I' => ["11111", "00100", "00100", "00100", "00100", "00100", "11111"],
            'K' => ["10001", "10010", "10100", "11000", "10100", "10010", "10001"],
            'L' => ["10000", "10000", "10000", "10000", "10000", "10000", "11111"],
            'M' => ["10001", "11011", "10101", "10101", "10001", "10001", "10001"],
            'N' => ["10001", "11001", "11001", "10101", "10011", "10011", "10001"],
            'O' => ["01110", "10001", "10001", "10001", "10001", "10001", "01110"],
            'P' => ["11110", "10001", "10001", "11110", "10000", "10000", "10000"],
            'Q' => ["01110", "10001", "10001", "10001", "10101", "10010", "01101"],
            'R' => ["11110", "10001", "10001", "11110", "10100", "10010", "10001"],
            'S' => ["01111", "10000", "10000", "01110", "00001", "00001", "11110"],
            'T' => ["11111", "00100", "00100", "00100", "00100", "00100", "00100"],
            'U' => ["10001", "10001", "10001", "10001", "10001", "10001", "01110"],
            'V' => ["10001", "10001", "10001", "10001", "10001", "01010", "00100"],
            'Y' => ["10001", "10001", "01010", "00100", "00100", "00100", "00100"],
            _ => null,
        };

    private static readonly string[][] DigitPatterns =
    [
        ["11111", "10001", "10001", "10001", "10001", "10001", "11111"],
        ["00100", "01100", "00100", "00100", "00100", "00100", "11111"],
        ["11111", "00001", "00001", "11111", "10000", "10000", "11111"],
        ["11111", "00001", "00001", "01111", "00001", "00001", "11111"],
        ["10001", "10001", "10001", "11111", "00001", "00001", "00001"],
        ["11111", "10000", "10000", "11111", "00001", "00001", "11111"],
        ["11111", "10000", "10000", "11111", "10001", "10001", "11111"],
        ["11111", "00001", "00010", "00100", "01000", "01000", "01000"],
        ["11111", "10001", "10001", "11111", "10001", "10001", "11111"],
        ["11111", "10001", "10001", "11111", "00001", "00001", "11111"],
    ];
}
