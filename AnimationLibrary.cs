using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using Imaging = System.Drawing.Imaging;

namespace BangHe
{
    internal sealed class AnimationLibrary
    {
        public const string DefaultName = "默认 · 耄耋猫挥棒";
        readonly string folder;
        readonly ObjectAnimationUsingKeyFrames builtIn;

        public AnimationLibrary(string directory)
        {
            folder = directory;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Bonk.gif"))
                builtIn = Decode(stream, true);
        }

        public string[] Names()
        {
            var files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.gif") : new string[0];
            return new[] { DefaultName }.Concat(files.Select(Path.GetFileName)
                .Where(name => name.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
                .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)).ToArray();
        }

        string LibraryPath(string name)
        {
            if (string.IsNullOrEmpty(name) || Path.GetFileName(name) != name || !name.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("无效的动画名称。");
            return Path.Combine(folder, name);
        }

        public void Remove(string name)
        {
            File.Delete(LibraryPath(name));
        }

        public ObjectAnimationUsingKeyFrames Load(string name)
        {
            if (name == DefaultName) return builtIn;
            using (var file = File.OpenRead(LibraryPath(name)))
                return Decode(file, false);
        }

        public string Import(string path, out ObjectAnimationUsingKeyFrames animation)
        {
            Uri uri;
            if (!Uri.TryCreate(path, UriKind.Absolute, out uri) || !uri.IsFile || uri.IsUnc ||
                !path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请选择本机上的 GIF 文件。");
            using (var input = File.OpenRead(path))
            {
                animation = Decode(input, false);
                Directory.CreateDirectory(folder);
                string name = Path.GetFileName(path);
                if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(LibraryPath(name)), StringComparison.OrdinalIgnoreCase))
                    return name;
                for (int suffix = 2; File.Exists(LibraryPath(name)); suffix++)
                    name = Path.GetFileNameWithoutExtension(path) + " (" + suffix + ").gif";
                input.Position = 0;
                using (var output = new FileStream(LibraryPath(name), FileMode.CreateNew, FileAccess.Write))
                    input.CopyTo(output);
                return name;
            }
        }

        static ObjectAnimationUsingKeyFrames Decode(Stream stream, bool withBat)
        {
            if (stream.Length > 20 * 1024 * 1024) throw new InvalidDataException("请选择不超过 20 MB 的 GIF。");
            var header = new byte[10];
            if (stream.Read(header, 0, header.Length) != header.Length || header[0] != 'G' || header[1] != 'I' || header[2] != 'F')
                throw new InvalidDataException("文件不是有效的 GIF。");
            if (BitConverter.ToUInt16(header, 6) > 4096 || BitConverter.ToUInt16(header, 8) > 4096)
                throw new InvalidDataException("GIF 的宽和高需要在 4096 像素以内。");
            stream.Position = 0;
            var animation = new ObjectAnimationUsingKeyFrames();
            long elapsed = 0;
            using (var source = Drawing.Image.FromStream(stream))
            {
                if (source.RawFormat.Guid != Imaging.ImageFormat.Gif.Guid)
                    throw new InvalidDataException("请选择 GIF 动画。");
                var dimension = Imaging.FrameDimension.Time;
                int count = source.GetFrameCount(dimension);
                if (count < 2 || count > 1200) throw new InvalidDataException("请选择包含 2 至 1200 帧的 GIF 动画。");
                byte[] delays = source.PropertyIdList.Contains(0x5100) ? source.GetPropertyItem(0x5100).Value : null;
                double scale = Math.Min(1, Math.Sqrt(32000000.0 / count / source.Width / source.Height));
                int width = Math.Max(1, (int)(source.Width * scale));
                int height = Math.Max(1, (int)(source.Height * scale));
                using (var canvas = new Drawing.Bitmap(width, height, Imaging.PixelFormat.Format32bppPArgb))
                using (var graphics = Drawing.Graphics.FromImage(canvas))
                {
                    var rect = new Drawing.Rectangle(0, 0, width, height);
                    for (int index = 0; index < count; index++)
                    {
                        source.SelectActiveFrame(dimension, index);
                        graphics.Clear(Drawing.Color.Transparent);
                        graphics.DrawImage(source, rect);
                        var data = canvas.LockBits(rect, Imaging.ImageLockMode.ReadOnly, canvas.PixelFormat);
                        try
                        {
                            var frame = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null,
                                data.Scan0, data.Stride * height, data.Stride);
                            frame.Freeze();
                            ImageSource pose = withBat ? BaseballBat.Compose(frame, index) : frame;
                            animation.KeyFrames.Add(new DiscreteObjectKeyFrame(pose, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(elapsed))));
                        }
                        finally { canvas.UnlockBits(data); }
                        int delay = delays != null && delays.Length >= (index + 1) * 4 ? BitConverter.ToInt32(delays, index * 4) : 0;
                        elapsed += delay > 0 ? delay * 10L : 100;
                    }
                }
            }
            animation.Duration = TimeSpan.FromMilliseconds(elapsed);
            animation.Freeze();
            return animation;
        }
    }
}
