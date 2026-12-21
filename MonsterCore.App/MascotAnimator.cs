using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using Imaging = System.Drawing.Imaging;

namespace MonsterCore.App;

internal sealed class MascotAnimator
{
    private const int FrameSize = 192;
    private readonly record struct Frame(BitmapSource Image, int Duration);

    private readonly Image _image;
    private readonly BitmapSource _idle;
    private readonly Dictionary<string, Task<Frame[]>> _clips = new();
    private BitmapSource? _failedImage;
    private bool _failed;
    private bool _blinking;
    private int _playback;

    public MascotAnimator(Image image)
    {
        _image = image;
        _idle = LoadPose("MonsterCore.png");
        _image.Source = _idle;
    }

    public bool IsPlaying { get; private set; }
    public bool CanPlayNavigation => !IsPlaying || _blinking;

    public void SetFailed(bool failed)
    {
        if (_failed == failed) return;
        _failed = failed;
        Stop();
    }

    public void Stop()
    {
        _playback++;
        IsPlaying = false;
        _blinking = false;
        _image.Source = _failed
            ? _failedImage ??= LoadPose("MonsterCore_icon_2_dead.png")
            : _idle;
    }

    public async Task PlayAsync(string file, bool blinking, bool allowWhileFailed)
    {
        if ((_failed && !allowWhileFailed) || !_image.IsVisible || !SystemParameters.ClientAreaAnimation) return;
        int playback = ++_playback;
        IsPlaying = true;
        _blinking = blinking;
        try
        {
            if (!_clips.TryGetValue(file, out var clip))
            {
                using var stream = Application.GetResourceStream(ResourceUri(file)).Stream;
                using var data = new MemoryStream();
                stream.CopyTo(data);
                byte[] bytes = data.ToArray();
                _clips[file] = clip = Task.Run(() => Decode(bytes));
            }

            foreach (var frame in await clip)
            {
                if (playback != _playback || !_image.IsVisible || !SystemParameters.ClientAreaAnimation) return;
                _image.Source = frame.Image;
                await Task.Delay(frame.Duration);
            }
        }
        finally
        {
            if (playback == _playback) Stop();
        }
    }

    private static Uri ResourceUri(string file) => new($"pack://application:,,,/Mascot/{file}");

    private static BitmapSource LoadPose(string file)
    {
        using var stream = Application.GetResourceStream(ResourceUri(file)).Stream;
        using var pose = new Drawing.Bitmap(stream);
        return RenderFrame(pose);
    }

    private static Frame[] Decode(byte[] bytes)
    {
        // GDI+ resolves GIF frame disposal and transparency before WPF displays each frame.
        using var data = new MemoryStream(bytes);
        using var animation = new Drawing.Bitmap(data);
        var dimension = Imaging.FrameDimension.Time;
        var frames = new Frame[animation.GetFrameCount(dimension)];
        var delays = animation.GetPropertyItem(0x5100)?.Value;
        for (int index = 0; index < frames.Length; index++)
        {
            animation.SelectActiveFrame(dimension, index);
            int delayOffset = index * sizeof(int);
            int duration = delays != null && delays.Length >= delayOffset + sizeof(int)
                ? Math.Clamp(BitConverter.ToInt32(delays, delayOffset), 2, 500) * 10 : 100;
            frames[index] = new(RenderFrame(animation), duration);
        }
        return frames;
    }

    private static BitmapSource RenderFrame(Drawing.Bitmap source)
    {
        // Resample still images and GIF frames on the same canvas so playback doesn't shift the icon.
        using var thumbnail = new Drawing.Bitmap(FrameSize, FrameSize, Imaging.PixelFormat.Format32bppArgb);
        using (var graphics = Drawing.Graphics.FromImage(thumbnail))
        {
            graphics.CompositingMode = Drawing.Drawing2D.CompositingMode.SourceCopy;
            graphics.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(source, new Drawing.Rectangle(0, 0, FrameSize, FrameSize));
        }

        using var png = new MemoryStream();
        thumbnail.Save(png, Imaging.ImageFormat.Png);
        png.Position = 0;
        var frame = BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }
}
