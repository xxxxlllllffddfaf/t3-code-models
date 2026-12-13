using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace T3Models
{
    static class IconBuilder
    {
        [STAThread]
        static void Main()
        {
            var sizes = new[] {16,24,32,48,64,128,256};
            using (var output = new BinaryWriter(File.Create(@"build\app.ico")))
            {
                output.Write((ushort)0);
                output.Write((ushort)1);
                output.Write((ushort)sizes.Length);
                int offset = 6 + sizes.Length * 16;
                foreach (int side in sizes)
                {
                    var icon = Art.Logo(side);
                    icon.Measure(new Size(side,side));
                    icon.Arrange(new Rect(0,0,side,side));
                    icon.UpdateLayout();
                    var bmp = new RenderTargetBitmap(side,side,96,96,PixelFormats.Pbgra32);
                    bmp.Render(icon);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bmp));
                    using (var stream = new MemoryStream())
                    {
                        encoder.Save(stream);
                        output.Write((byte)side);
                        output.Write((byte)side);
                        output.Write((ushort)0);
                        output.Write((ushort)1);
                        output.Write((ushort)32);
                        output.Write((int)stream.Length);
                        output.Write(offset);
                        long next = output.BaseStream.Position;
                        output.Seek(offset,SeekOrigin.Begin);
                        output.Write(stream.ToArray());
                        offset += (int)stream.Length;
                        output.BaseStream.Position = next;
                    }
                }
            }
        }
    }
}
