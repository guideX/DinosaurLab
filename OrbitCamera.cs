using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DinosaurLab;

public sealed class OrbitCamera
{
    private const float MinDistance = 4f;
    private const float MaxDistance = 35f;
    private float yaw = 0f;
    private float pitch = -0.18f;
    private float distance = 16f;
    private bool orbiting;

    public Matrix View { get; private set; }
    public Matrix Projection { get; private set; }

    public OrbitCamera(GraphicsDevice graphicsDevice)
    {
        Projection = Matrix.CreatePerspectiveFieldOfView(
            MathHelper.ToRadians(55f),
            graphicsDevice.Viewport.AspectRatio,
            0.05f,
            250f);
        View = Matrix.Identity;
    }

    public void Reset()
    {
        yaw = 0f;
        pitch = -0.18f;
        distance = 16f;
    }

    public void Update(InputState input, Vector3 subject)
    {
        var rightMouse = input.Mouse.RightButton == Microsoft.Xna.Framework.Input.ButtonState.Pressed;
        if (rightMouse && !orbiting) orbiting = true;
        if (!rightMouse) orbiting = false;
        if (orbiting)
        {
            yaw -= input.MouseDeltaX * 0.008f;
            pitch += input.MouseDeltaY * 0.006f;
            pitch = MathHelper.Clamp(pitch, -0.25f, 1.05f);
        }

        distance -= input.ScrollDelta * 0.01f;
        distance = MathHelper.Clamp(distance, MinDistance, MaxDistance);

        var offset = Vector3.Transform(
            new Vector3(0f, 0f, distance),
            Matrix.CreateRotationX(pitch) * Matrix.CreateRotationY(yaw));
        var position = subject + offset + Vector3.Up * 1.5f;
        View = Matrix.CreateLookAt(position, subject + Vector3.Up * 2.3f, Vector3.Up);
    }
}
