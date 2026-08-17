using Microsoft.Xna.Framework.Input;

namespace DinosaurLab;

public sealed class InputState
{
    public KeyboardState Keyboard { get; private set; }
    public KeyboardState PreviousKeyboard { get; private set; }
    public MouseState Mouse { get; private set; }
    public MouseState PreviousMouse { get; private set; }
    public bool HasPreviousMouse { get; private set; }

    public void Update()
    {
        PreviousKeyboard = Keyboard;
        PreviousMouse = Mouse;
        Keyboard = Microsoft.Xna.Framework.Input.Keyboard.GetState();
        Mouse = Microsoft.Xna.Framework.Input.Mouse.GetState();
        HasPreviousMouse = true;
    }

    public bool Pressed(Keys key) => Keyboard.IsKeyDown(key) && !PreviousKeyboard.IsKeyDown(key);
    public bool Down(Keys key) => Keyboard.IsKeyDown(key);
    public int MouseDeltaX => HasPreviousMouse ? Mouse.X - PreviousMouse.X : 0;
    public int MouseDeltaY => HasPreviousMouse ? Mouse.Y - PreviousMouse.Y : 0;
    public int ScrollDelta => HasPreviousMouse ? Mouse.ScrollWheelValue - PreviousMouse.ScrollWheelValue : 0;
}
