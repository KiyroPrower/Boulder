namespace Boulder.Sdk.Models;

public readonly record struct RgbaColor(byte R, byte G, byte B, byte A = 255)
{
    public static readonly RgbaColor White = new(255, 255, 255);
    public static readonly RgbaColor Info = new(135, 215, 255);
    public static readonly RgbaColor Success = new(110, 240, 150);
    public static readonly RgbaColor Warning = new(255, 210, 90);
    public static readonly RgbaColor Error = new(255, 105, 105);
    public static readonly RgbaColor Accent = new(185, 145, 255);
}
