using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using MonglePet.PetLibrary;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace MonglePet.Windows;

internal sealed record WindowsDecodedImage(
    string Path,
    int Width,
    int Height,
    byte[] BgraPixels);

internal sealed class WindowsDecodedImageCache
{
    private static readonly object CacheLock = new();
    private static readonly Dictionary<string, Task<WindowsDecodedImage>> Images =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, (long Length, long Modified)> Stamps = new(StringComparer.OrdinalIgnoreCase);

    public async Task<WindowsDecodedImage> GetAsync(string path)
    {
        string fullPath = System.IO.Path.GetFullPath(path);
        var stamp = await Task.Run(() =>
        {
            var file = new FileInfo(fullPath);
            return (file.Length, file.LastWriteTimeUtc.Ticks);
        });
        Task<WindowsDecodedImage> result;
        lock (CacheLock)
        {
            if (!Stamps.TryGetValue(fullPath, out var previous) || previous != stamp) Images.Remove(fullPath);
            if (!Images.TryGetValue(fullPath, out Task<WindowsDecodedImage>? image))
            {
                // WinRT I/O and the pixel buffer copy both run outside the UI thread.
                image = Task.Run(() => DecodeAsync(fullPath));
                Images.Add(fullPath, image);
                Stamps[fullPath] = stamp;
                _ = image.ContinueWith(completed =>
                {
                    lock (CacheLock)
                    {
                        if (completed.IsFaulted || completed.IsCanceled)
                        {
                            if (Images.TryGetValue(fullPath, out var current) && ReferenceEquals(current, completed))
                            {
                                Images.Remove(fullPath);
                                Stamps.Remove(fullPath);
                            }
                        }
                        while (Images.Count > 16 || Images.Values.Where(t => t.IsCompletedSuccessfully).Sum(t => (long)t.Result.BgraPixels.Length) > 128 * 1024 * 1024)
                        {
                            string? oldest = Images.FirstOrDefault(pair => pair.Value.IsCompleted).Key;
                            if (oldest is null) break;
                            Images.Remove(oldest);
                            Stamps.Remove(oldest);
                        }
                    }
                }, TaskScheduler.Default);
            }
            result = image;
        }
        return await result;
    }

    public static void InvalidateDirectory(string directory)
    {
        string prefix = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        lock (CacheLock)
            foreach (string key in Images.Keys.Where(key => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToArray())
            {
                Images.Remove(key);
                Stamps.Remove(key);
            }
    }

    private static async Task<WindowsDecodedImage> DecodeAsync(string path)
    {
        // Keep the WinRT decoder's lifetime independent of the editable source file.
        byte[] encoded = await File.ReadAllBytesAsync(path);
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(encoded.AsBuffer());
        stream.Seek(0);
        BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream);
        using SoftwareBitmap bitmap = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            new BitmapTransform(),
            ExifOrientationMode.IgnoreExifOrientation,
            ColorManagementMode.DoNotColorManage);
        int byteCount = checked(bitmap.PixelWidth * bitmap.PixelHeight * 4);
        var buffer = new global::Windows.Storage.Streams.Buffer((uint)byteCount);
        bitmap.CopyToBuffer(buffer);
        var pixels = new byte[byteCount];
        using DataReader reader = DataReader.FromBuffer(buffer);
        reader.ReadBytes(pixels);
        return new WindowsDecodedImage(
            path,
            bitmap.PixelWidth,
            bitmap.PixelHeight,
            pixels);
    }
}

internal static class WindowsImagePreviewFactory
{
    public static UserPetProcessedFrame CenterOnCanvas(
        UserPetProcessedFrame frame,
        int canvasWidth,
        int canvasHeight)
    {
        if (canvasWidth < frame.Width || canvasHeight < frame.Height)
        {
            throw new ArgumentOutOfRangeException(
                nameof(canvasWidth),
                "공통 캔버스는 현재 프레임보다 작을 수 없습니다.");
        }

        var pixels = new byte[checked(canvasWidth * canvasHeight * 4)];
        int offsetX = (canvasWidth - frame.Width) / 2;
        int offsetY = (canvasHeight - frame.Height) / 2;
        for (int row = 0; row < frame.Height; row++)
        {
            System.Buffer.BlockCopy(
                frame.BgraPixels,
                row * frame.Width * 4,
                pixels,
                ((((offsetY + row) * canvasWidth) + offsetX) * 4),
                frame.Width * 4);
        }
        return new UserPetProcessedFrame(canvasWidth, canvasHeight, pixels);
    }

    public static Task<ImageSource> CreateTransparentAsync(
        UserPetProcessedFrame frame) => CreateSourceAsync(
            frame.BgraPixels,
            frame.Width,
            frame.Height);

    public static async Task<ImageSource> CreateCheckerboardAsync(
        UserPetProcessedFrame frame,
        int checkerSize = 10)
    {
        byte[] pixels = CompositeCheckerboard(
            frame.BgraPixels,
            frame.Width,
            frame.Height,
            checkerSize);
        return await CreateSourceAsync(pixels, frame.Width, frame.Height);
    }

    private static async Task<ImageSource> CreateSourceAsync(
        byte[] pixels,
        int width,
        int height)
    {
        var source = new WriteableBitmap(width, height);
        using Stream stream = source.PixelBuffer.AsStream();
        await stream.WriteAsync(pixels);
        source.Invalidate();
        return source;
    }

    public static UserPetProcessedFrame FullImage(WindowsDecodedImage image) =>
        new(image.Width, image.Height, image.BgraPixels);

    private static byte[] CompositeCheckerboard(
        byte[] source,
        int width,
        int height,
        int checkerSize)
    {
        bool usesDarkBackground = Microsoft.UI.Xaml.Application.Current.RequestedTheme ==
            Microsoft.UI.Xaml.ApplicationTheme.Dark;
        byte lighter = usesDarkBackground ? (byte)54 : (byte)240;
        byte darker = usesDarkBackground ? (byte)46 : (byte)230;
        var result = new byte[source.Length];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int offset = ((y * width) + x) * 4;
                byte background = ((x / checkerSize) + (y / checkerSize)) % 2 == 0
                    ? lighter
                    : darker;
                int inverseAlpha = 255 - source[offset + 3];
                result[offset + 0] = (byte)Math.Min(255, source[offset + 0] + ((background * inverseAlpha + 127) / 255));
                result[offset + 1] = (byte)Math.Min(255, source[offset + 1] + ((background * inverseAlpha + 127) / 255));
                result[offset + 2] = (byte)Math.Min(255, source[offset + 2] + ((background * inverseAlpha + 127) / 255));
                result[offset + 3] = 255;
            }
        }
        return result;
    }
}
