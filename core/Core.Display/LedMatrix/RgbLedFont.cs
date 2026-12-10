using System.Drawing;
using System.Runtime.InteropServices;

namespace Core.Display.LedMatrix
{
    public class RgbLedFont : IDisposable
    {
        [DllImport("LedMatrix/librgbmatrix", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        internal static extern IntPtr load_font(string bdf_font_file);

        [DllImport("LedMatrix/librgbmatrix", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        internal static extern int draw_text(IntPtr canvas, IntPtr font, int x, int y, byte r, byte g, byte b, string utf8_text, int extra_spacing);

        [DllImport("LedMatrix/librgbmatrix", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        internal static extern int vertical_draw_text(IntPtr canvas, IntPtr font, int x, int y, byte r, byte g, byte b, string utf8_text, int kerning_offset);

        [DllImport("LedMatrix/librgbmatrix", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        internal static extern void delete_font(IntPtr font);

        public RgbLedFont(string bdf_font_file_path)
        {
            _font = load_font(bdf_font_file_path);
        }
        internal IntPtr _font;

        internal int DrawText(IntPtr canvas, int x, int y, Color color, string text, int spacing=0, bool vertical=false)
        {
            if (!vertical)
                return draw_text(canvas, _font, x, y, color.R, color.G, color.B, text, spacing);
            return vertical_draw_text(canvas, _font, x, y, color.R, color.G, color.B, text, spacing);
        }

        #region IDisposable Support
        private bool disposedValue = false;

        protected virtual void Dispose(bool disposing)
        {
            if (disposedValue) return;
            // A font whose load failed (no LED library, as on a Mac) has nothing to free; calling into
            // the missing library from the finalizer would crash the whole process.
            if (_font != IntPtr.Zero) delete_font(_font);
            disposedValue = true;
        }
        ~RgbLedFont()
        {
            Dispose(false);
        }
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }
        #endregion
    }
}