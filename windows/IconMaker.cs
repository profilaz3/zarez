#if MAKE_ICON
using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace VoiceDesktop
{
    static class IconMaker
    {
        // Render the WPF artwork once, at each Explorer and tray size.
        [STAThread] public static void Main(string[] args)
        {
            var sizes=new[]{16,20,24,32,40,48,64,96,128,256};
            using(var file=new BinaryWriter(File.Create(args[0])))
            {
                file.Write((ushort)0);file.Write((ushort)1);file.Write((ushort)sizes.Length);
                int offset=6+16*sizes.Length;
                foreach(int size in sizes)
                {
                    var mark=new BrandMark(size,true);
                    mark.Measure(new Size(size,size));
                    mark.Arrange(new Rect(0,0,size,size));
                    mark.UpdateLayout();
                    var target=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);
                    target.Render(mark);
                    var png=new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(target));
                    using(var bytes=new MemoryStream())
                    {
                        png.Save(bytes);
                        file.Write((byte)(size%256)); file.Write((byte)(size%256));
                        file.Write((ushort)0);file.Write((ushort)1);file.Write((ushort)32);
                        file.Write((int)bytes.Length);file.Write(offset);
                        var pos=file.BaseStream.Position;
                        file.BaseStream.Position=offset;
                        file.Write(bytes.ToArray());
                        offset+=(int)bytes.Length;
                        file.BaseStream.Position=pos;
                        if(size==256 && args.Length>1)File.WriteAllBytes(args[1],bytes.ToArray());
                    }
                }
            }
        }
    }
}
#endif
