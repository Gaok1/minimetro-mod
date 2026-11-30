using System;
using System.IO;
using System.Text;

namespace MiniMetroGA
{
    /// <summary>
    /// Registros em JSON Lines na pasta do mod (validation.jsonl, selftest.jsonl).
    /// Sem serializador: o mscorlib stripado nao garante nenhum, e o numero tem
    /// que sair com ponto decimal qualquer que seja a cultura do sistema.
    /// </summary>
    public static class Jsonl
    {
        /// <summary>Numero em JSON sem depender da cultura do sistema (virgula decimal).</summary>
        public static string Num(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return "null";
            long scaled = (long)Math.Round(Math.Abs(v) * 10000.0);
            long ip = scaled / 10000, fp = scaled % 10000;
            var sb = new StringBuilder(24);
            if (v < 0 && scaled != 0) sb.Append('-');
            sb.Append(ip);
            if (fp != 0)
            {
                sb.Append('.');
                string f = fp.ToString();
                for (int i = f.Length; i < 4; i++) sb.Append('0');
                sb.Append(f.TrimEnd('0'));
            }
            return sb.ToString();
        }

        /// <summary>String em JSON, com aspas.</summary>
        public static string Str(string s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < ' ') sb.Append(' ');
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        /// <summary>A pasta do mod (a de cima de bin/).</summary>
        public static string Dir()
        {
            string bin = Path.GetDirectoryName(typeof(Jsonl).Assembly.Location);
            return Path.GetDirectoryName(bin);
        }

        /// <summary>Acrescenta uma linha em &lt;mod&gt;/file.</summary>
        public static void Append(string file, string line)
        {
            try
            {
                string path = Path.Combine(Dir(), file);
                var bytes = Encoding.UTF8.GetBytes(line + "\n");
                using (var f = new FileStream(path, FileMode.Append, FileAccess.Write))
                    f.Write(bytes, 0, bytes.Length);
            }
            catch (Exception e)
            {
                Log.Warn("nao gravou " + file + ": " + e.Message);
            }
        }
    }
}
