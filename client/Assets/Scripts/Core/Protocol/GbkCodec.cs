using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Qqtang.Core.Protocol
{
    /// <summary>
    /// Self-contained pure-C# GBK (CP936) bidirectional codec (all 21791 double-byte characters).
    /// Eliminates dependency on System.Text.Encoding.CodePages / Mono I18N.CJK so Chinese room names,
    /// chat messages, map titles, and item names round-trip identically across PC, Android, iOS, and WebGL/MiniGames.
    /// </summary>
    public static class GbkCodec
    {
        private const int LeadMin = 0x81;
        private const int LeadMax = 0xFE;
        private const int TrailMin = 0x40;
        private const int TrailMax = 0xFE;
        private const int TrailStride = TrailMax - TrailMin + 1; // 191
        private const int TableEntries = (LeadMax - LeadMin + 1) * TrailStride; // 24066

        private static readonly object InitLock = new object();
        private static ushort[] _gbkToUnicode;
        private static ushort[] _unicodeToGbk;

        private static void EnsureTables()
        {
            if (_gbkToUnicode != null) return;
            lock (InitLock)
            {
                if (_gbkToUnicode != null) return;
                byte[] compressed = Convert.FromBase64String(CompressedTableBase64);
                byte[] raw = new byte[TableEntries * 2];
                using (var ms = new MemoryStream(compressed))
                using (var gz = new GZipStream(ms, CompressionMode.Decompress))
                {
                    int off = 0;
                    while (off < raw.Length)
                    {
                        int n = gz.Read(raw, off, raw.Length - off);
                        if (n <= 0) break;
                        off += n;
                    }
                }

                var toUni = new ushort[TableEntries];
                var toGbk = new ushort[65536];
                for (int i = 0; i < TableEntries; i++)
                {
                    ushort cp = (ushort)(raw[i * 2] | (raw[i * 2 + 1] << 8));
                    toUni[i] = cp;
                    if (cp != 0 && toGbk[cp] == 0)
                    {
                        int b1 = LeadMin + (i / TrailStride);
                        int b2 = TrailMin + (i % TrailStride);
                        toGbk[cp] = (ushort)((b1 << 8) | b2);
                    }
                }
                _unicodeToGbk = toGbk;
                _gbkToUnicode = toUni;
            }
        }

        public static byte[] GetBytes(string text)
        {
            if (string.IsNullOrEmpty(text)) return Array.Empty<byte>();
            EnsureTables();
            byte[] buf = new byte[text.Length * 2];
            int pos = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch < 0x80)
                {
                    buf[pos++] = (byte)ch;
                }
                else
                {
                    ushort gbk = _unicodeToGbk[ch];
                    if (gbk != 0)
                    {
                        buf[pos++] = (byte)(gbk >> 8);
                        buf[pos++] = (byte)(gbk & 0xFF);
                    }
                    else
                    {
                        // Replace non-GBK characters (e.g. emoji) safely with ASCII '?' so server GBK re-encoding never fails
                        buf[pos++] = (byte)'?';
                    }
                }
            }
            if (pos == buf.Length) return buf;
            byte[] result = new byte[pos];
            Buffer.BlockCopy(buf, 0, result, 0, pos);
            return result;
        }

        /// <summary>
        /// Encodes to GBK without ever splitting a 2-byte character across the maxBytes boundary.
        /// </summary>
        public static byte[] EncodeSlot(string text, int maxBytes)
        {
            if (string.IsNullOrEmpty(text) || maxBytes <= 0) return Array.Empty<byte>();
            EnsureTables();
            byte[] buf = new byte[maxBytes];
            int pos = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch < 0x80)
                {
                    if (pos + 1 > maxBytes) break;
                    buf[pos++] = (byte)ch;
                }
                else
                {
                    ushort gbk = _unicodeToGbk[ch];
                    if (gbk != 0)
                    {
                        if (pos + 2 > maxBytes) break;
                        buf[pos++] = (byte)(gbk >> 8);
                        buf[pos++] = (byte)(gbk & 0xFF);
                    }
                    else
                    {
                        if (pos + 1 > maxBytes) break;
                        buf[pos++] = (byte)'?';
                    }
                }
            }
            if (pos == buf.Length) return buf;
            byte[] result = new byte[pos];
            Buffer.BlockCopy(buf, 0, result, 0, pos);
            return result;
        }

        public static string GetString(byte[] raw, int offset, int count)
        {
            if (raw == null || count <= 0 || offset < 0 || offset >= raw.Length) return string.Empty;
            EnsureTables();
            int end = Math.Min(raw.Length, offset + count);
            var sb = new StringBuilder(end - offset);
            int i = offset;
            while (i < end)
            {
                byte b1 = raw[i++];
                if (b1 == 0) break;
                if (b1 < 0x80)
                {
                    sb.Append((char)b1);
                }
                else if (b1 >= LeadMin && b1 <= LeadMax && i < end)
                {
                    byte b2 = raw[i];
                    if (b2 >= TrailMin && b2 <= TrailMax && b2 != 0x7F)
                    {
                        i++;
                        ushort cp = _gbkToUnicode[(b1 - LeadMin) * TrailStride + (b2 - TrailMin)];
                        sb.Append(cp != 0 ? (char)cp : '?');
                    }
                    else
                    {
                        sb.Append('?');
                    }
                }
                else
                {
                    sb.Append('?');
                }
            }
            return sb.ToString();
        }

        private static readonly string CompressedTableBase64 =
            "H4sIAAAAAAAC/9y5ZZDbyrfo62QcZmaYyTiwQ5owM4MtybYsS5Zs2ZIssMWWJszMzIw7zMzMzMycHeZkfPepV6/q1a16596v/7O+" +
            "dXet1dW/7rV69ersTrszhzOns5CzqLOUs5KzsjPVWcVZ1VnDWcdZ15nhrO9s6GzsbOFs42zrbOfs4Ozk7OaEnF6nz4k5cWfYGXHS" +
            "TsYZdXJOwSk6Y864U3LKTs1pOBNO02k5M529nL2dfZx9nf2cA5wDnYOcg51DnEOdw5wjnKOdNttE53TnDOcs51znPOd85xLnKud6" +
            "5wbnRucW5zbnducO507nHude5z7nCecZ53nnBecl5y3nbecd5wPnI+cz53PnS+db5z/Od84Pzs/O784fzp/O384sp82V3ZXisrty" +
            "uHK6crlyu/K58ruKuoq5irtKuEq6yrsquFJdVVzVXTVctVy1XXVcGa76roauxq6mruauVq7Wrjautq52rg6ujq7Ori6urq5uru6u" +
            "Hi7Y5XEhLsoVdrEuziW4RFfcJblUl+ZKuCxXpquXq7ern2uga5BrsGuYa7hrhGu0a6xrvGuia7Jrimuaa7prpmuWa7Zrrmu+a4Fr" +
            "kWuxa6lrtWuta4Nro2uTa7Nri2uba7trh2una5drt2uPa69rn+uA66DrkOuY67jrhOuk67TrjOus65LrsuuK66rrmuum67brgeuR" +
            "64nrqeu567Xrjeu966Prs+uL66vrm+uH65frt+uPK+mygdnA7GAKaAdzgDnBXGBuMA+YF7TZ8oEFwcJgEbAYWAIsCZYCy4EVwIpg" +
            "ZTANrAKmg9XAmmBdEAAzwHpgfbAB2BBsBDYGm4BNweZgS7A12AZsC7YDO4AdwU5gV7Ab2B3sCYIgBMKgG/SACOgDUdAP4iABkmAQ" +
            "DIEUGAYjIA2yYBTkQB4UQBGMgxIogwqoghqogwaYADPBXmBvsC/YDxwEDgaHgEPB4eAIcBQ4GhwDjgXHgxPAieAkcDI4BZwKTgOn" +
            "gzPAmeAscDY4B5wLzgPngwvAheAicDG4FFwOrgJXg2vBdeB6cAO4EdwMbgG3gtvA7eAOcCe4B9wL7gP3gwfAg+Ah8DB4BDwKHgOP" +
            "gyfAk+Ap8DR4BjwLngMvgBfBS+Bl8Ap4FbwO3gBvgrfBO+Bd8B54H3wAPgQfgY/BJ+BT8AX4EnwFvgbfge/BD+BH8DP4FfwGfgd/" +
            "gD/B3+AfMAtMgjYoG5QdSoHsUA4oN2Sz5YHyQvmhAlBBqBBUGCoCFYOKQyWgklApqDRUBioLlYPKQxWgilAlqDKUBlWB0iEHVBWq" +
            "BlWHakB/QTWhWlBtqA5UFwKgDKgeVB9qADWEGkGNoSZQU6gZ1BxqAbWEWkHtoM5QN6gH5IRcEAjBkBvyQSjkh3CIgEgoCIUgCopA" +
            "NMRCUYiHBEiGNKg31B8aAA2BhkLDoRHQaGgMNB6aAE2EJkFToKnQTGg2NA+aDy2AFkFLoOXQCmgl9De0CloLrYO2QDugndAuaB+0" +
            "HzoIHYIOQ0ehE9Ap6Cx0DroAXYIuQ1egq9A16Dp0A7oJ3YLuQPeg+9Aj6DH0FHoGPYdeQC+hV9Ab6B/oA/QR+gx9g7IgO5wDzgPn" +
            "g/PDheDCcDG4OFwCLg9XhCvBqXAaXAV2wFXhavBfcC24LpwB14MbwA3hFnAruAPcEe4Ed4a7wF3h7rATdsEw7Ia9sA9GYZvND2Mw" +
            "DhNwEA7BYTgC0zALc7AIx+A4LMEKrMI6bMAJ2IQtOBPuBfeG+8B94f7wQHgIPBQeBg+HR8Cj4NHwGHgsPA4eD0+AJ8GT4anwNHg6" +
            "PAOeCc+CZ8Nz4aXwMng5vAJeB6+HN8Bb4K3wNng7vAPeCe+Cd8N74L3wAfggfAg+Ah+Fj8En4FPwGfgsfA4+D1+EL8NX4Kvwdfgm" +
            "fAu+Dd+B78L34AfwQ/gR/Bh+Cj+Dn8Mv4JfwK/g1/AZ+C/8Dv4M/wB/hT/Bn+Av8Ff4Gf4d/wb/hP3A2d3Z3itvuzuXO487rzufO" +
            "7y7oLuIu6i7mLu4u7S7nLu+u6K7kTnOnux3uau7q7hrumu5a7truum7AneGu567vbuBu6G7kbuxu4m7hbulu427n7uDu5O7u7uHu" +
            "6QbdHjfq9rtxN+Fm3JxbcMfccbfmNt293H3cfd393P3dA92D3EPcI9wj3aPd490T3P/Gffck92T3FPdU93T3DPcs9xz3XPd890L3" +
            "IvdS9wr3Kvdq9xr3Wvd69wb3Rvcm92b3FvdW93b3DvdO9y73Hvde9z73Afdh9xH3Ufcx93H3Ofd59wX3Jfdl91X3Lfcd9133PfdD" +
            "9yP3c/dn9093ljvptnmye3J4cnnyeYp7SnvKeMp6ynvSPOkeh+cvD+Cp72nkaexp5mnpae1p62nn6eDp6Ons6erp4enpcXpcHsiD" +
            "eQgP6Ql6Qh7KE/EwnqiH9wge0RPzxD2SR/YoHsPTy9Pb098zwDPIM8QzzDPCM9IzyjPaM84zyTPFM8Mz0zPXM9+zwLPQs8iz2LPM" +
            "s86zwbPJs9WzzbPds9Ozy7PHs89z2HPUc8pz2nPNc8Nz2/PA89DzyPPY88Tz2vPG887z3vPB89nzxfPV883z3fPD88uT5bF5s3tT" +
            "vHZvDm9ub15vPm9+bwFvQW9RbzFvCW9JbylvaW8Zb1lveW8Fb0VvJW+q1+Gt6rXZqntreGt6a3vreRt4G3obeZt4m3qbeZt7W3rb" +
            "eNt5O3o7e7t4u3t7eHt6nV6XF/LCXrfX4/V5Ua/fi3lxL+ElvUFvyBv2Rrycl/eKXtmreFWv5tW9hreXt7e3n3eAd5h3uHesd5x3" +
            "vHeid7J3inead7p3hne2d453vnehd5F3sXeJd6l3mXe5d6X3b+8q72rvGu9a7zrveu8G7ybvFu827w7vLu8e737vAe9B7yHvYe8x" +
            "73HvCe8p72nvOe957wXvVe917w3vTe8t723vPe8D7yPvc+9L71vvP9733g/ez96v3u/eH96f3l/e396kNzuSgtiRHEhOJBeSF8mH" +
            "FEAKI0WQokgxpDhSAimJlELKIGWR8kgFpDKSiqQhDqQqUh2pgfyF1ETqIHURAKmPNEQaI02QZkgLpCXSCmmDtEXaIe2RDkhHpBPS" +
            "GemCdEW6Id0RFwIiEAIjbsSLIAiG4AiBkEgQCSEUYrNFEAZhkSgSRyRERhREQ3TEQBKIhWQivZDeSD+kPzIAGYgMQgYjQ5ChyAhk" +
            "JDIKGY2MQcYi45CJyCRkMjIVmYZMR2YgM5FZyGxkDjIXmYfMRxYgC5FFyGJkKbIMWY6sQFYifyOrkNXIGmQtsg7ZgGxENiGbkS3I" +
            "VmQbsgPZiexCdiN7kX3IfuQAchA5hBxGjiBHkWPIceQEchI5jZxBziLnkPPIBeQicgm5jFxFriE3kJvIHeQx8hR5hjxHXiAvkVfI" +
            "G+Qf5B3yEfmEfEW+Id+RX8hvxObL5svuy+HL5cvny+8r4CvoK+Qr7CviK+or5ivuK+Er6SvlK+0r4yvrK+er4Kvoq+xL9aX50n0O" +
            "X1VfNV9NX4avnq+Br6Gvka+xr4mvha+lr7Wvra+9r4Ovo6+Tr4uvq6+7D/a5fR6f14f4UJ/fF/ZFfIwv6ov5JJ/iU32az/AlfJm+" +
            "Xr7evn6+/r4BvoE+m22Qb4RvpG+Ub7RvnG+8b4Jvom+Sb6pvmm+6b4Zvpm+Wb7Zvrm+eb75vgW+Zb6VvlW+Nb71vg2+jb7Nvq2+b" +
            "b7tvp2+Xb7dvj2+vb59vv++A76DviO+o75jvuO+E76TvlO+M76zvgu+i77Lvmu+677bvju+e76Hvke+x76nvme+574Xvpe+V77Xv" +
            "je8f33vfB99H3yffF99X3zffL99vX5Yv6cuGpqB2NAeaG82D5kXzowXRQmhhtChaDC2OlkRLoaXRsmg5tDxaAa2EpqFVUAdaFa2G" +
            "VkdroDXRWmhttA5aF81A66H10QZoI7Qx2gRtijZDm6Mt0JZoK7Q12gZti7ZD26Md0U5oZ7QL2hXthnZHnagLBVEYdaNeFEF9qB/F" +
            "UBwNoAQaREMohYbRCEqjLBpFOZRHBTSOSqiMKqiKaqiOGmgCNVELzUR7ob3RPmhftB86AB2MDkWHoyPQkehodAw6FrXZxqHj0Qno" +
            "RHQSOhWdhk5HZ6Az0TnoXHQeuhBdhC5Gl6BL0WXocnQFugpdja5B16Lr0PXoBnQjugndjG5Bt6Lb0O3oDnQnugvdje5F96H70QPo" +
            "IfQwegQ9hh5HT6An0VPoafQMehY9h55HL6CX0MvoFfQaeh29gd5Eb6G30TvoXfQeeh99gD5EH6GP0afoM/Q5+gJ9ib5C36Lv0A/o" +
            "R/Qz+gX9hn5Hf6K/0N/oHzQLTaI2fzZ/ij+HP6c/tz+PP68/nz+/v6C/sL+Iv6i/mL+Uv7S/nL+Cv6K/sj/Vn+av4q/qr+6v5Qf8" +
            "9fz1/Q39jfzN/S39rfyt/W387f0d/Z383fw9/D39oB/2u/1+P+4P+Ak/6Q/6KX/ET/tZf9TP+Xm/4Bf9MX/cL/llv+JX/Zo/4bf8" +
            "vf19/H39/f0D/AP9w/yj/GP8Y/3j/RP8E/2T/FP90/wz/bP9c/xz/fP8C/wL/Yv8i/3L/TbbCv8a/1r/Bv9G/2b/Fv9W/zb/dv8O" +
            "/y7/Hv9e/37/Af9B/yH/Yf8R/1H/cf8J/0n/Gf9Z/zn/ef9V/zX/Tf9t/z3/ff8D/0P/I/8T/zP/c/9L/yv/a/9b/z/+d/73/g/+" +
            "j/5P/s/+L/6v/m/+7/6f/t/+P/4svw3LjuXF8mEFsIJYIawwVhQrjpXASmKlsDJYWawcVgGriKViaVg6VhWrhlXH/sJqYrWw2lgd" +
            "rC4GYPWxhlhjrAnWFGuGNcdaYq2w1lhbrB3WHuuAdcQ6Y12w7lgPrCfmxFwYiEEYjLkxD4ZgPgzF/BiOBTACI7EgFsIoLILRGIOx" +
            "GIfxmIjFsDgmYTKmYCqmYTqWifXC+mB9sX5Yf2wgNggbjA3BhmLDsOHYCGwkNgobjY3BxmLjsPHYBGwiNgmbgk3FpmHTsRnYTGwW" +
            "Nhebh83HFmALsUXYYmwJthRbhi3HVmArsb+x1dgazGZbi63D1mMbsI3YFmwbth3bie3CdmN7sL3YfuwAdhg7gh3FjmHHsRPYKew0" +
            "dhY7h53HLmAXscvYVew6dhO7hd3G7mL3sPvYI+wJ9hR7jr3AXmFvsLfYP9g77D32EfuEfca+YF+xb9h37Af2E/uF/cb+YFlYErPh" +
            "2fDseApux3PgOfFceG48L54Pz48XwAvihfDCeBG8KF4ML46XwEvjZfCyeDm8PF4Br4hXwivjqXgaXgVPxx14VbwaXh2vgf+F18Rr" +
            "4bXxOnhdHMAz8Pp4Q7wR3gRvijfDm+Mt8JZ4K7w13hZvh7fHO+Ad8U54Z7wL3hXvhnfHe+A9cSfuwmEcwUk8hFN4FOdwEY/jEi7j" +
            "Gm7gJm7hmXgvvA/eF++PD8AH48Px0fg4fDw+EZ+ET8an4tPxBfgKfCX+N74GX4uvw9fjG/FN+HZ8F74b34MfwA/ih/ET+En8FH4a" +
            "P4ufw8/jNttF/Ap+Fb+GX8dv4DfxW/ht/A7+AH+EP8af4c/xl/gr/DX+Bn+Lv8M/4B/xT/hn/Av+Ff+G/8GzcFsgeyAlkCOQK5A7" +
            "kC+QP1AgUDBQOFA0UCxQKlAmUC5QMVApUDmQGqgSqBqoHqgR+CtQM1A7UCdQNwAE6gXqBxoGGgUaB9oHOgQ6BToHegR6BuCAO+AJ" +
            "IAFfAA1gATwQCBCBYCAcoAPRABfgA0JADMQC8YAS0AJ6wAgkAmbACmQG+gT6BvoF+gcGBoYEhgaGBYYHRgRGBUYHxgTGByYEJgem" +
            "BKYF5gXmBxYEFgYWBZYGlgWWB1YEVgZWBdYF1gc2BDYFtgS2BXYGdgV2B/YE9gUOBA4FDgeOBo4FjgdOBE4GTgXOBM4GzgXOBy4E" +
            "LgYuB64ErgauBa4HbgRuBW4H7gTuBu4F7gceBB4FHgeeB14GXgfeBP4JvAt8CHwMfAp8DnwJfA18C3wP/Aj8DPwO/AlkBZIBG2Gz" +
            "ZSPsRA4iN5GHyEvkI/ITBYhCRGGiCFGUKEaUIEoRpYkyRFmiPFGBqERUJlKJNKIK4SCqE38RNYlaRF0CIDKIekR9oiHRiGhMNCGa" +
            "Es2I5kQLojXRhmhLtCPaEx2IjkQnogvRlehJOAkXARIQARNuwkN4CYTwEX4CIwIESQSJEEERYSJC0ARDsESU4AiBiBMSoRAqoRE6" +
            "kSBMwiIyiV5Eb6IP0ZfoR/QnBhADiUHEEGIoMYwYTowgRhKjiNHEGGIsMY4YT0wgJhKTiMnEFGIqMY2YTswgZhKziTnEXGI+sYBY" +
            "SCwiFhNLiKXEMmI5sYJYSfxNrCJWE2uItcQ6Yj2xgdhIbCI2E1uIrcQ2Ygexk9hF7Cb2EHuJfcR+4gBxkDhEHCaOEMeI48QJ4iRx" +
            "ijhNnCHOEeeJC8RF4hJxmbhCXCWuEdeJG8RN4hZxh7hPPCAeE0+IV8Qb4u2/9N8TX4ivxHfiB/GT+EX8JpKEjbSTucg8ZF4yH1mA" +
            "LEgWJYuRpciKZCWyMplKppFVyHTSQVYna5B/kTXJWmRdEiDrkfXJBmRDshHZlGxGtiJbk23ItmR7shPZmexCdiW7kd3JnqSTdJEg" +
            "CZEw6SYR0keipJ/EyABJkEEyREZImmRIloySHMmTAimSMTJOSqRMKqRKJkiL7EX2JweRg8kh5DByJDmKHEuOI8eTk8mZ5BxyHrmI" +
            "XEwuIZeSK8m/yVXkanINuY5cT24gN5KbyC3kLnI3uYfcS+4nD5AHyUPkYfIIeZQ8Rh4nT5CnyTPkWfIceZ68QF4hr5LXyRvkTfIW" +
            "eYe8S94j75MPyIfkI/Ix+YR8Sj4jn5MvydfkG/It+Q/5jnxPfiA/kp/IL+R38gf5i/xN/iFzBHMGcwXzBPMHCwQLBgsHiwaLB0sG" +
            "ywTLBssHKwQrBlODacEqwfTgv6+tYM1grWCdIBCsF6wfbBBsGGwUbBxsEmwebBlsFWwdbBtsF2wf7BDsGOwU7BzsEuwa7BbsHuwR" +
            "7Bl0Bl1BKOgJ+oNYEA8GgmQwGAwFI0EmGA1yQTEoBeWgFjSCiaAZzAz2DvYL9g8OCA4JDg+OC44PTghOCk4JTg1OD84OzgnOC84P" +
            "LgguDC4OLgkuDS4LLg+uCP4dXB1cE1wf3BDcGNwU3BzcEtwW3BHcGdwV3B3cF9wfPBA8GDwUPB48ETwVPB08F7wcvBK8GrwVvB28" +
            "E7wXvB98FHwcfBp8FnwRfBl8E3wXfB/8GPwU/Bz8GvwW/BH8GfwdzBXKHcoTyhfKHyocKhIqFioVKh0qG6oYqhRKC1UJpYdqhWqH" +
            "6oSAUEaoXqh+qEGoUahxqEmoaahZqGWoVahNqEOoY6hTqHOoS6hrqFuoR8gZcoWgkDvkCSEhXwgN4aFAiAwFQ6EQFWJCbEgKqSEt" +
            "ZIQSISvUPzQw9G++HxocGhYaHhoRGhkaHRoTGh+aEJoYmhSaEpoWmhGaGZoVmhuaH1oUWhxaGloWWhH6O7QqtC60IbQ5tDW0LbQ9" +
            "tDO0K7Q3tC+0P3QgdDB0KHQ4dCR0PHQidDJ0JnQ2dC50PnQhdCl0OXQldC10PXQzdDt0L/Qw9Cj0OPQk9DT0KvQh9DH0JfQt9D30" +
            "K/Q79CeUFUqGslMplJ3KQeWi8lL5qPxUYaoIVZQqRhWnSlKlqNJUGaocVZ6qQFWkUqk0ykFVp2pQf1G1qNpUHaouBVAZVD2qPtWA" +
            "akg1ohpTTaimVDOqOdWCakm1otpQbal2VHuqA9WR6kR1prpS3amelIsCKZhyUx4KoXwUSvkpjMKpAEVSQSpEUVSEoimGYimeEiiR" +
            "ilFxSqJkSqU0SqcMyqQyqV5Ub6oP1ZfqR/WnBlADqUHUYGoINZQaRg2nRlAjqVHUaGosNY6aQE2kJlGTqSnUNMpmm07NoGZSs6jZ" +
            "1BxqLjWfWkAtpBZRi6kl1FJqGbWcWkWtptZS66j11AZqI7WJ2kxtobZS26gd1E5qF7Wb2kPtpfZTB6iD1GHqCHWUOkYdp05SZ6iz" +
            "1DnqPHWBukxdpa5R16kb1E3qFnWbukPdpe5R96kH1EPqEfWYekI9pZ5TL6iX1CvqNfWGekv9Q72j3lMfqI/UJ+oz9ZX6Rn2nflA/" +
            "qV/Ub+oPlUXZwtnC2cMpYXs4RzhXOE+4WLh4uEy4fLhCuGK4crhKuGq4Wrh6uEa4Zrh2uG4YCGeE64UbhhuFm4SbhpuFm4dbhNuF" +
            "O4Q7hjuFu4VdYTDsDSNhX9gfxsKBMBEmw8FwKEyFw2E6zIS5sBrWwkY4EbbCmeHe4T7hfuFB4cHhIeFh4eHhEeGR4THhseFx4fHh" +
            "CeGJ4anhWeG54Xnh+eEl4eXhFeG/w6vCa8PrwuvDG8KbwpvDW8LbwtvDO8K7wvvCB8IHwzbb4fDp8PnwxfDV8N3wvfCD8MPwk/Cr" +
            "8Ovw+/DH8Jfw9/CP8M/wr7AtkhKxR3JEckbyRvJF8kcKRApFCkeKRopFikdKREpFSkfKRMpHqkaqRWpEakVqR+pEgEhGpH6kQaRh" +
            "pFGkcaRJpHmkRaRVpHWkTaRtpEOkc6RLpFsEisARd8QTQSK+CBrxR7AIHglEiEgoQkeYCBvhIkJEjMQickSJaBE9YkQSkcxIr0jf" +
            "SL9I/8iAyKDIkMjQyLDI8MiYyLjIpMiUyNTItMiMyKzI7MicyNzIvMj8yILIosjSyPLI6sj6yMbIpsjWyLbIzsjuyN7I/siByMHI" +
            "ocjhyNHI8ciJyKnI6ciZyMXI5ciVyNXI9ciNyM3IrcjtyJ3I3cj9yKPIk8jTyLPI88iLyOvIm8g/kXeR95EPkU+RL5FvkR+Rn5Ff" +
            "kd+RrEgKbadz0rno3HQeOi9dgC5IF6GL0iXoknQpujRdhi5LV6Ar0Wl0FTqdttkcdDW6Ol2DrknXoevSAJ1B16Pr0w3pRnRjugnd" +
            "lG5Ot6Bb0W3odnR7uivdne5B96SdtIsGaYh2014aoX20n8ZonA7QBB2kQzRFh+kITdMMzdIcLdAiHaMlWqYVWqU1WqcNOkGbtEX3" +
            "ofvS/ej+9AB6ID2IHkIPp0fSo+jR9Bh6LD2OHk9PoCfSU+ip9Ax6Jj2bnkPPpefRC+iF9CJ6Mb2EXkYvp1fQK+lV9Gp6Pb2R3kRv" +
            "prfQ2+id9G56L72P3k8fpA/TR+hj9HH6BH2SPkWfps/Q5+mL9GX6Cn2VvkbfpG/Rt+k79F36Pv2Afkg/pp/Sz+kX9Ev6Ff2afkO/" +
            "pf+h39Hv6Q/0R/oT/Zn+Qn+lv9Hf6R/0T/oX/Zv+Q2fRSTobk51JYexMDiYnk4vJzeRl8jH5mQJMQaYQU5gpwhRjijMlmJJMKaYM" +
            "U5Ypx5RnKjAVmUpMZSaVsdnSmCpMOlOVqcZUZ2owfzG1mNoMwGQw9Zj6TGOmGdOCacm0Ydoy7Zj2TAemE9OZ6cZ0Z3oyTgZkYMbN" +
            "eBgfgzIYE2CCTIihGJphmCjDMTwjMHFGYmRGZXQmwZhMJtOL6c30Yfoy/Zj+zABmIDOIGcwMYYYyw5jhzEhmFDOaGceMZyYwk5mp" +
            "zDRmOjOTmc3MY+YzC5nFzBJmObOSWcWsYdYxG5lNzGZmC7OV2cZsZ3Ywu5jdzD5mP3OAOcQcZ04wJ5lTzFnmAnORucxcYa4yN5ib" +
            "zC3mNnOHucvcY+4zD5nHzBPmFfOa+ch8Yj4zX5jvzA/mF/Ob+cNkMUkmG2tnc7C52NxsHjYfW4AtzBZhi7Il2VJsabYsW44tz1Zk" +
            "U9k0tgqbzlZla7B/sTXZWmwdFmDrsfXZxmwTtinbjG3OtmRbs23YdmwHtiPbie3MdmG7st3YnqyTBVmIRdl/f1dYnA2wBEuyITbM" +
            "RliGjbI8K7AiG2PjrMpqrM4m2Ey2F9uH7cv2YwewA9lB7BB2GDucHcmOYkezY9hx7Hh2AjuRncxOYaey09iZ7Cx2NjuHncvOZxew" +
            "C9lF7GJ2CbuUXcYuZ/9mV7Gr2TXsWnY9u4HdyG5iN7Nb2W3sdnYHu4vdze5h97L72QPsQfYQe5g9wh5lj7HH2RPsSfYUe5o9w55l" +
            "z7Hn2QvsRfYSe5m9wl5lr7HX2RvsLfYee599wD5kH7GP2SfsU/Y5+4J9xb5m37Bv2X/Yd+wH9gv7lf3O/mR/sX/YbNHs0ZSoPZoj" +
            "mjOaK5o/WjBaKFokWjRaLFoyWjpaJlo2Wj5aMVo5mhpNi1aJpkcd0WrRGtE6USBaL1o/2ijaONok2jTaPNoi2iraOto22iHaMdo5" +
            "2i3aPdozCkc9UW/UF0Wj/igWxaNENByNROkoG41GxWgsKkXVqBE1ozZbZrRXtHe0T7RfdGB0cHRIdFh0eHRkdHR0bHRcdHx0QnRS" +
            "dHJ0SnRqdHp0VnROdEF0YXRRdGl0efTv6JrouujG6KbolujO6K7o7uie6N7ovuj+6IHooejR6LHo8eiJ6Mnoqejp6Jno2ei56NXo" +
            "tej16O3o/ejD6OPok+iz6PPoi+ir6Ovo2+g/0Y/RL9Gv0W/R79Ef0Z/RX9Hf0axoNi47l8LZuZxcAa4wV5QrzpXgSnNluLJcOa48" +
            "V5GrxFXm0rgqXDrn4Kpy1bjqXE2uFlebq8PV5QAug2vANeQacc245lxrrjPXnevJuTiYQzgfh3J+DuNwLsARHMkFOYGLcXFO4mRO" +
            "4VRO43QuwWVyvbjeXB+uL9eP688N4AZyg7mh3AhuJDeKG82N4cZy47jx3ERuEjeZm8pN46ZzM7lZ3GxuDjeXm8fN5xZwC7lF3BJu" +
            "KbeM+5tbxa3m1nDruI3cJm4Lt43bzu3gbLad3C5uN7eH28vt4/ZzB7nD3BHuKHeMO86d4E5xZ7hz3HnuAneRu8xd4a5x17mb3G3u" +
            "DneXu8fd5x5yj7gn3FPuGfece8G95F5xr7k33FvuHfeR+8R95r5y37jv3C/uD5fFJTkbn51P4e18Tj4Xn5vPw+fl8/OF+CJ8Mb44" +
            "X4IvyZfiS/Nl+LJ8Ob48X4GvyKfyaXwV3sFX5avx1fka/F98Tb4WX4evy2fw9fj6fEO+Ed+Yb8I345vzLfhWfBu+Ld+e78B35Dvx" +
            "nfkufFe+G9+d78H35J28iwd5iId5N+/lER7l/TzOB/ggT/FhnuYZPspzPM8LfIyP8zKv8Bqv8waf4E2+N9+H78f35wfwg/gh/DB+" +
            "ND+GH8uP5yfwE/lJ/GR+Cj+dn8HP4mfz8/j5/AJ+Ib+IX8wv4Zfyy/jl/N/8Kn4Nv45fz2/gN/Gb+a38Nn4Hv5Pfxe/h9/I22z5+" +
            "P3+AP8Qf5o/wR/lj/HH+BH+SP82f5c/zF/lL/GX+Kn+Nv87f4G/yt/g7/F3+Hv+Qf8Q/5p/wT/ln/HP+Bf+Sf8W/5t/w//Dv+Pf8" +
            "B/4T/5n/wn/lv/Hf+R/8T/4X/5vP4m1CNiG7kCLYhRxCTiGXkFvII+QT8gsFhIJCIaGwUEQoKhQTigslhJJCGaGsUE4oL1QQKgqV" +
            "hTShipAuOISqQjWhhlBTqCXUFuoIgFBPqC80EBoJjYUmQlOhmdBcaCG0FtoIbYV2Qnuho9BJ6CJ0FboJ3YUeQk/BKbgESIAFt+AR" +
            "vAIi+ARMCAiEQApBISSEhYhAC6wQFTiBFwRBFGJCXJAEWVAETdAFQ0gIpmAJmUJvoY/QT+gvDBAGCYOFIcIwYbgwQhgpjBJGC2OE" +
            "scI4YYIwWZgiTBWmCdOFmcIsYbYwR5grzBPmCwuERcJiYYmwVFgmLBf+rTALK4VVwlphnbBe2CBsFDYJm4UtwlZhm7Bd2CHsFHYJ" +
            "u4U9wl5hn7BfOCAcFA4Jh4UjwlHhmHBcOCGcFE4Jp4UzwlnhnHBeuCBcFC4Jl4UrwlXhmnBduCHcFG4Jt4U7wl3hnnBfeCA8FB4J" +
            "j4UnwlPhmfBceCG8FF4Jr4U3wlvhH+Gd8F74IHwUPgmfhS/CV+Gb8F34IfwUfgm/hT9ClpAUbGI2MbuYItrFHGJOMZeYW8wj5hXz" +
            "ifnFAmJBsZBYWCwiFhWLicXFEmJJsZRYWiwjlhXLieXFCmJFsZLoEKuK1cUa4l9iTbGWWFusI9YVATFDrC82EBuKjcQmYnOxhdhS" +
            "bC22EduK7cQOYkexi9hN7C72FJ2iSwRFSIRFt+gRvSIi+kRUxERcDIiESIpBMSRSIifyoijGxLgoibKoiKqoibpoiAnRFC0xU+wt" +
            "9hP7iwPEgeIwcaRos40Vx4sTxIniJHGqOE2cIc4UZ4lzxXnifHGBuFBcLC4Rl4rLxOXiCnGl+Le4WlwjrhXXievFDeJGcZO4Tdwh" +
            "7hR3ibvFPeJecZ94QDwsHhGPicfFE+JJ8ZR4RjwnXhAvijfEW+Id8a54T7wvPhAfiY/FJ+JT8Zn4XHwhvhTfiG/Ff8T34gfxo/hZ" +
            "/Cp+E7+LP8Vf4m8xS0yKtli2WPZYSsweyx3LE8sbyxfLHysYKxorFSsfqxCrGKscqxJzxGrGasVqxzJi9WONYo1jTWPNYs1jLWKt" +
            "Yq1j7WMdYh1jXWLdYz1iPWPOmCsGxeCYO4bE0Jg/hsXCsUiMibGxaEyMxWLxmBSTY2pMjyViViwz1jvWJ9Y3NiA2MDY0NiI2OjYm" +
            "Ni42PjYpNjk2LTY9NiM2MzY7Njc2LzY/tjC2OLYytia2PrYhtiW2NbYttj22K3YgdjB2KHY4dix2PHYidjp2NnYudj52MXYpdiNm" +
            "s92M3Yrdid2N3Y89iT2LPY+9jL2JvY19jH2O/YglY7Z49nhKPEc8Zzx3PE88b7xAvFC8cLxIvFi8eLxEvGS8dLx8vEK8UrxyPDWe" +
            "Fq8ST49XjVeP14jXiteO140D8QbxRvHG8SbxZvHW8TbxdvEO8a7xHnEw7o0jcV8cjeNxIh6MU/FwnI4z8Wici4vxWDweV+JqXIvr" +
            "8UTcjPeK9473ifeL948PiA+MD4oPiQ+ND4+PiI+Oj4mPi0+IT4xPjk+Pz4jPjM+Kz47PjS+OL4uvia+Nb4hvjG+Ob4lvi2+P74zv" +
            "iu+O74nvje+LH4wfih+On4ifjJ+Kn42fi5+PX4hfil+OX4lfjV+P34rfjt+J348/ij+OP40/j7+Iv4y/ir+Nv4u/j3+Mf45/iX+N" +
            "f4//jP+JZ8WTcZuUTcoupUh2KaeUS8ot5ZHySYWkolIxqYRUWiojlZPKSxWlSlKaVFWqJlWX/pJqSXUkQMqQ6ksNJZutkdRYaio1" +
            "l1pILaVWUmupjdRWaid1lDpJnaUuUlepm9Rd6iG5JFCCJFjySj7JL2FSQCIkUgpJlBSWIhItMRIrRSVO4iVBiklxSZYUSZU0SZcM" +
            "KSGZkiVlSr2k3lIfqa/UTxooDZIGS0OlEdJIabQ0RhorjZPGS5OkydIUaao0TZouzZBmSbOlOdI8ab60UFokLZGWSsulldLf0mpp" +
            "jbRWWidtkDZLW6Ud0k5pj7RP2i8dkA5LR6Sj0jHphHRSOiWdkc5K56QL0iXpmnRDuindlu5Id6XH0nPplfRaeiO9lf6R3knvpQ/S" +
            "R+mT9EX6Kn2Tvks/pV/Sb+mPlCUlJZucTU6R7XIOOZecW84r55PzywXkgnJhuYhcVC4pl5JLy2XksnI5ubxcQa4oV5JT5TS5iuyQ" +
            "q8rV5OpyLbmODMj15AZyQ7mx3ERuKjeTm8st5JZya7mN3FZuJ9ts7eUOcke5i9xV7ib3kJ2ySwZlSIZlt+yRvTIi+2S/jMm4TMhB" +
            "OSRTckSmZUaOypzMy4IsyjFZlhVZlXU5IZuyJfeS+8j95P7yAHmgPEgeLA+Rh8nD5RHyaHmMPEGeKE+SJ8tT5KnyNHm6PEOeKc+S" +
            "Z8tz5HnyfHmBvFBeLC+Rl8rL5OXySvlveZW8Wl4jr5XXyevlDfJGeZO8Rd4qb5d3yLvk3fIeea+8T94vH5QPy0fko/Ix+bh8Qj4l" +
            "n5bPyGflc/J5+YJ8Wb4iX5WvydflG/JN+ZZ8W74j35Xvy4/kx/IT+an8TH4uv5Bfyq/k1/Ib+a38Xv4gf5Q/yZ/lL/JX+Zv8Xf4h" +
            "/5R/yb/lP3KWnJRtSjYlu5Ki2JUcSk4ll5JbyaPkVfIp+ZUCSkGlkFJYKaoUU4orJZSSSimltFJGKa9UUCoqlZTKSqqSpqQrDqWq" +
            "Uk2prtRQ/lJstppKLaW2UkepqwBKhlJPqa80UBopjZUmSjOludJCaam0UlorbZS2SjulvdJB6ah0UjorXZSuSjelu9JTcSqgAimw" +
            "4lY8ildBFJ+CKn4FU3AloBBKUAkplBJWIgqtMAqrRBVO4RVBkRRV0RRdMRRL6aX0Vvoo/ZRBymBliDJUGa6MUEYqY5SxyjhlgjJR" +
            "maRMUWYoM5XZyhxlvrJAWagsUhYrS5SlyjJlubJCWan8raxSNiiblC3KVmWbskvZp+xXjihHlWPKceWkclo5o5xVzinnlQvKReWS" +
            "clm5olxVrinXlVvKHeWuck95oDxUHimPlafKK+Uf5b3yQfmofFI+K1+Ur8p35afyS/mtZClJxaZmU7OrKapdzaHmVHOpudV8an61" +
            "gFpQLaQWUYuqxdVSajm1vFpBrahWUiurqWqaWkVNVx1qNbW6WkP9S62p1lJrq3XUemp9tYFqszVUG6tN1KZqM7W52kJtqbZSW6tt" +
            "1LZqO7W92kHtpHZWu6hd1e5qT9Wlgiqkwqpb9aheFVF9Kqr6VUzFVUINqiGVUsNqRGVUXhVUUY2pcVVWFVVVDTWhmqql9lL7qH3V" +
            "/uoAdaA6SB2sDlGHqcPVEepIdZQ6Rh2rjlPHqxPVSepkdYo6TZ2uzlBnq3PUueo8db66SF2sLlGXqsvU5eoK9W91lbpaXauuU9er" +
            "G9SN6iZ1i7pN3a7uUHepu9U96l51n7pfPaAeVA+pR9Sj6jH1uHpCPameUk+rZ9Sz6nn1gnpRvaReVq+p19Ub6k31lnpbvaPeVe+p" +
            "99WH6iP1sfpEfaa+UF+qr9TX6hv1rfpOfa9+UD+qn9TP6hf1q/pN/a7+VH+pv9U/apaaVG1aNi27lqLZtRxaLi23lkfLq+XT8msF" +
            "tIJaIa2wVkQrqhXTimsltJJaKa20VkYrq9ls5bTyWkWtklZZS9XStCpauubQqmrVtBpaTa22Vkerq9XT6msNtGZaC62V1kZrq7XT" +
            "2msdtI5aJ62r1k3rrjk1lwZqkObWPJpX82mohmkBjdRCWkSjNUbjNEETtZgW1xRN1XTN0EzN0jK1PlpfrZ82WBuiDdOGayO0kdoo" +
            "baw2XpuoTdKmaFO1adp0bYY2U5ulzdbmaHO1edp8baG2SFusLdGWasu05doKbaX2t7ZKW62t0zZqm7TN2lZtl7Zb26Pt1fZp+7UD" +
            "2lHtmHZcO6md0k5rZ7Tz2kXtsnZFu6pd025ot7Tb/67/P16AbEB2YLvtZPbj2VfaUoAcQPHKZLJk5aqVS1cuU7l85QqViwMlgNxA" +
            "HiAvkA/IDxQACgKFgJJAKaAwUATYaLtu+2ZrlFYtrXpakbRCaX+l1UjLndY4rWzasjRHWuW0olVmpdVMq5NGpfVI65LWMq1CWihN" +
            "SpPT6DQmrWJaw7QGae2qtqm6wVavcv3KKan25FLbg+TDJFB5ha1kas6qOaqedpx3nHMcdxxzLHIsdGx2bHI0rzw5dWLqpNQpqcWA" +
            "/3z4SqqaqqXqqUZqItVMtVIzU3ul/n/HR6aPSh+dPiZ9bPq49PHpE9Inpk9Kn5w+JX1q+rT06ekz0memz0qfnT4n3UhPpJvpVnpm" +
            "eq/03ul90vum90vvnz4gfWD6oPTB6UPSh6YPSx+ePiI9lE6lh9Mj6XQ6k86mR9O5dD79v+apXC+1Xlq9KvXS6znqVa1XrV71ejXq" +
            "/Vd/KJVKDadGUulUJpVNjaZyqXyqkCqm2v5HSLZk9mRK8mkyRzJnMlcydzJPMm8yXzJ/skCyYLJQsnCySLJosliyeLJEsmSyVLJ0" +
            "skyybLJcsnyyQrJislKycjI1mZaskkxPOpJVk9WS1ZM1kn8layZrJWsn6yTrJoFkRrJesn6yQbJhslGycbJJsmmyWbJ5skWyZbJV" +
            "snWyTbJtsl2yfbJDsmOyU7Jzskuya7JbsnuyR7Jn0pl0JcEklIST7qQn6U0iSV8STfqTWBJPBpJE8nHyP59+W6Ad0B7oAHQEOgGd" +
            "gS5AV6Ab0B3oAfQEnIALAAEIgAE34AG8AAL4ABTwAxiAAwGAAEggCIQACggDEYAGGIAFogAH8IAAiEAMiAMSIAMKoAIaoAMGkABM" +
            "wAIygV5Ab6AP0BfoB/QHBgADgUHAYGAIMBQYBgwHRgAjgVHAaGAMMBYYB4wHJgATgUnAZGAKYPsfKouAxcASYCmwDFgOrABWAn8D" +
            "q4DVwBpgLbAOWA9sADYCm4DNwBZgK7AN2A7sAHYCu4DdwB5gL7AP2A8cAA4Ch4DDwBHgKHAMOA6cAE4Cp4DTwBngLHAOOA9cAC4C" +
            "l4DLwBXgKnANuA7cAG4Ct4DbwB3gLnAPuA88AB4Cj4DHwBPgKfAMeA68AF4Cr4DXwBvgLfAP8A54D3wAPgKfgM/AF+Dr/8A9mJQy" +
            "OWVKytSUaSnTU2akzEyZlTI7ZU7K3JR5KfNTFqQsTFmUsiRlacqylOUpK1JWpvyd8r/rb0zZlLI5ZUvK1pRtKdtTdqTsTNmVsjtl" +
            "T8relH0p+1MOpBxMOZxyJOVoyrGU4yknUk7+b/oNsxplNc1qltU6q01Wy6xWWW2z2mW1z+qQ9V9jzbNaZDXOapKV8W+rflaDrP+J" +
            "Z7+wvYi9qL2Yvbi9hD2bvaS9lL20vYy9rL2cvby9gr2ivZK9sj3VnmavYk+3O+xV7dXs1e017H/Za9pr2Wvb69jr2v8PKZU9w17P" +
            "Xt/ewN7QDtkb2Rvbm9ib2pvZm9tb2FvaW9lb29vY29rb2dvbO9g72jvZO9u72Lvau9m723vYe9qddtd/Y/9U9tPZb2YvVrlEZUfl" +
            "hpVzpOZJnZ46I3Vm6qzUEmmV0qqkwWlsWjRtfxrogByww+3wOLwOxOFzoA6/A3PgjoCDcJCOoCPkoBxhR8RBOxgH64g6OAfvEByi" +
            "I+aIOySH7FAcqkNz6I5BjsGOIY6hjmGO4Y4Rjn8zEscox2jHGMdYxzjHeMcExxTHVMc0xx7HXscjx2PHE8dTR56q09KKAhWAiv8/" +
            "fpst20PbuWwPbMWyvbSVy/bCVjPbW9uFbG9sPbN9sl3K9vHfsvBP25VsP2zXst3IdivbnWy/ba9sUHabrUO2LtlsNir7/2snR0bO" +
            "jFwZuTPyZOTNyJeRP6NARsGMQhmFM4pkFM0ollE8o0RGyYxSGaUzymSUzSiXUT6jQkbFjEoZlTNSM9IyqmSkZzgyqmZUy6ieUSPj" +
            "//7kpAJpQBUgHXAAVYFqQHWgBrCk3vj6E+rPrT+v/vz6i+ofqX+u/sX6l+pfrQ9kPUo++feWTk3N+DeTKlz5/9H/DcwB5gJ/gCwg" +
            "JzAPmA90zeqW1T2rR1bPLGeWKwvMgrLgLE+WNwvJ8mX5s7AsPCuQRWSRWcGsUBb1ry+GsyJZdBaTxWZxWXyWkCX+N/6Z67+Lm45s" +
            "juyOFIfdkcOR05HLkduRx5HXkc+R31HAUdBRyFHYUcRR1FHMUdxRwlHSUcpR2lHGUdZRzlHeUcFR0VHJUdmR6khzVHGkOxyOqo5q" +
            "juqOGo6/HDUdtRy1HXUcdR2AI8NRz1Hf0cDR0NHI0djRxNHU0czR3NHC0dLRytHa0cbR1tHO0d7RwdHR0cnR2dHF0dXRzdHd8d/T" +
            "v6Pd1e5rj7TH2hPtqfZMe6690l5rX7Sv2g/tj5alJTWbnl236zn0nHouPbeeR8+n59cL6IX0wnoRvaheXC+tl9HL6pX0ynoVPV2v" +
            "qlfTq+u19bo6oNfT6+sN9UZ6M7253kJvqbfR2+rt9PZ6B72j3knvrHfRbbaueje9u95Dd+ouHdLdukf36oiO6n4d03E9oBM6qQd1" +
            "Sg/rEZ3WGZ3Vozqn87qgi7qkK7qq/ydHTU3XdUNP6KZu6Zl6L7233kfvq/fTB+gD9UH6YH2IPkwfro/UR+tj9XH6BH2iPlmfok/V" +
            "p+kz9Jn6LH22Plefp8/XF+qL9CX6Un2Zvlxfoa/UV+lr9LX6Rn2LvlXfpu/Qd+p79L36Pn2/flA/rB/Rj+rH9OP/kjutn9HP6Zf0" +
            "y/oV/ap+Tb+u39Bv6bf1O/pd/b7+UH+kP9af6M/0F/or/bX+Rv9Hf6e/1z/on/TP+hf9q/7tP5r+d/2H/lP/pf/W/+hZelK3GdmM" +
            "7IbdyGXkNvIZ+Y0CRkGjiFHUKGYUN0oYJY1SRmmjjFHeqGBUNCoZlY1Uo4qRblQzahg1jdpGXSPDqGc0NpoYTY1mRnOjpdHKaG20" +
            "MdoZ7Y0ORkejk9HZ6GJ0NboZ3Y0eRk/DZnMaLgM0IAM23IbHQAzUIIyQQRlhI2LQBmOwRtTgDN4QDNGIGZIhG6qhGbphGAkj0+hl" +
            "9Db+k+n3Mfoa/YwBxmBjqDHMGG6MNEYZo42xxjhjgjHJmGxMMaYa04zpxgxjpjHLmG3MMeYZC4yFxiJjsbHEWGosM5Ybq4zVxhpj" +
            "rbHOWG9sMDYam4zNxhZjq7HN2G7sMHYau409xl5jn7HfOGAcNA4Zh40jxlHjmHH8X3InjJPGKeO0ccY4a5wzzhsXjIvGZeOKcdW4" +
            "Zlw3bhg3jVvGbeOucd94aDw1nhsvjJfGK+O18cZ4a7w3Phgf/6PpfzK+GN+NH8ZP45fx2/hjZBm2RLZE9kRKIkciZyJXInciTyJv" +
            "Il8if6JgonCiaKJ4okSiZKJUolyiQqJionIiNZGWqJJIT1RNVEv8laiTaJBolGiaaJFomWidaJtol2if6JDolOic6JroluiZABNQ" +
            "Ak64E94EkvAl0ITNRiTIRDARSlCJcCKSoBPRBJfgE2IilognpIScUBJqQk8kEmbCSvRO9En0TfRL9E8MTAxKDE4MTQxLjEj8J9Mf" +
            "mRiVGJ0YmxiXGJ+YmJiSmJaYmZiTmJuYn1icWJ5YkViZ+DuxKrE2sS2xPbErsTuxP3EgcTBxLHE6cSZxLnE+cSFxMXE5cT1xM3Er" +
            "cSdxN3E/8SDxMPE08TLxJvE28U/iXeJj4lPiS+Jr4lvie+Jn4lfiTyIrkd20mznNXKbNltvMY+YzC5gFzUJmEbOoWcwsbpY0y5rl" +
            "zQpmRTPVrGJWM6ubtcw6Zl0zw6xnNjIbm03NZmZzs6XZ1mxndjD/k+l3NDuZnc0uZlezm9nddJouEzQhEzbdptf0majpNzETNwkz" +
            "aIZMygybtMmYrBk1OZM3BTNmxk3JVEzV1EzdNMyEaZqW2cvsbfY1B5gDzUHmEHOYOcocbY41x5kTzInmZHOqOc2cYc40Z5tz/iU3" +
            "15xnzjcXmAvNReZic4m5zFxurjBXmn+bq8zV5hpzrbne3GBuNrea28zt5g5zp7nL3G3uMfea+8wD5kHzsNnN23r6YV/1yDlPHu8B" +
            "zySzh9li2D9W/8HjMjO0mdPHzageG4X/dOWJzGB3BH4O7MKtG5idPWf+gBBmjfphwNCRm0DGf4raLK8d3CMCh9+6q3ly9hGhpYnP" +
            "xJXw6XHmjNHhMgMJX5MZ4QFNtH7m+Wh/sxOtuBzj7oRL9Z7EvNVr0Xq41uBBMwdEu2hS+Ey4geux0c09Hz7Vf/nEOuRwbi4/cNDF" +
            "/pe4o5ljh0PTxoHpY+8Nvjcwh7voKAY+Yh43T5qnzTPmZfOqedO8Zd4x75r3zAfmQ/OR+dh8Yj4zn5svzJfmK/O1+cZ8a743P5lf" +
            "zK/mN/On+cv8YyZNm5XdSrFyWDmtvFZ+q6BVyCpsFbGKWsWs4lYJq6RVyiptlbPKWxWsilaqVcVKtxxWNesvq6Zls9Wy6liAlWHV" +
            "s+pbDaymVnOrpdXKam21szpYHa1OVherq9XN6m71sHpaTstlwZbb8lheC7F8Fmr5rYA1dNiP6Xddqag6ax6+MbwsvIXtNXbc3Jya" +
            "HJ2UuSkEuUu5R044M7DCuEVTC4AntFz+16Ey6uqRHv+7wbWi1fvUIL71r534EmPHf5/QYmLzBVfEMpOK9+kbXJF5bWjLYVfFm+I1" +
            "MRs5gvyReDuNYPIGjwYXTDiIHho0YCI+fe2MnRNKDqg1rm14v+uGm3SvnPD3hNUTek7MxQnBmYO4kdfmjqFqwn+ZseBY5pL8QtqH" +
            "d6ET0AboSLSM82SvvrM2K4RFWkErZNFW1OItwYpbkiVbiqVamqVbhpWwTMuyMq3eVh+rrzXIGmwNsYZbI6yR1ihrtDXGmmBNtKZY" +
            "U61p1nRrhjXTmmXNtuZYc6151nxrkbXEWmott1Zaq6211jprvbXR2mRtsbZZ260d1k5r17/091j7rAPWQeuQddg6Yh21jlnHrRPW" +
            "SeuUddo6Y52zzlsXrIvWJeuydcW6al2zblg3rVvWXeuedd96YD20nlhHEya5W38wZC39Irx16qMY5j4MF6IPTZ3ap66rHNlocMlB" +
            "owelS6di+mxvJOD+6WFGPvAVcKaQjNi674uJJUPP6PL6wZFgtGc4bVzMqjH++CQ+eGdI6rDCsw65pw0fI74NvQgNUM4Ozhh82bki" +
            "dn7YWfpm3z/8D7brkGlupM8K11ioe7xdID7+UuSku9aQRkOeRrdktqTv41MD/xDPxxwLf472Hmujd0W6jhgzq9TYygM+Tl3hLDx9" +
            "6cz8bEn9mfXCemW9s95bH6yP1mfri/XN+mH9tH5Zv62UTHtmjsycmbkyc2fmzcyXWTCzUGbhzGKZJTLLZJbLrJhZOTM1My0zPbN6" +
            "5l+ZNTPrZNbNzMisl1k/s2Fmo8yWma0z22a2y2yf2SGzU2aXzK6Z3TK7Z/bM/F9E3fN7W38fBvDOtm1/Z9ve4jZNUyZt065JjWOb" +
            "6dam2NbOtm3btm3z2W/Pv/C6znWdj+77bQTMgBWwAaGAAwgDgoKcQDgQCUQB0UAM4ALcQCwQB8QDHiABSARSgFQgDUgHMoBMIAvI" +
            "BgAABCAABlAAA3CAAEiAAmhgiL1F+KBIPB83zSMoa2Tc+KzewW1MrMq4SvJaePqEJKc8iOhvm5kar6e4FsUudMNRQson/0Nynd44" +
            "PCH+fZTonRQgVa+QG/sOPGN3zKjtmmQLNVSDnkczKTdk3NXSLxc/AsvZPmWVcTexRnvv6s2iUouHEnipYBwSHqsexhfH7U4db95g" +
            "TuIqRcxz7nZ5czOzqmutoTIxIHzU8A1jc+oYXpMtLD/MaTOWWXmtfP7ZwP7k2EBYIgOwAAcIgATIgA74gZlAHpAPBIAiYC5QAswD" +
            "FgCLgCXAMmA5sAJYCawCVgNrgLXAZmALsBXYBuwAdgK7gN3AXmAfcAA4CBwCjgBHgWPAKeA0cAY4C5wHLgAXgSvAVeAacAO4CdwC" +
            "bgN3gLvAPeA+8AB4+E//EfAYeAI8BZ4DL4CXwGvgDfAWeAe8Bz4Cn4EvwDfgO/AT+AX8Bv4Af4EgsCxYDiwPVgQrgZXBKmBVsBpY" +
            "HRwFLDNdzakd+0Qs73jovh2BQ8MTWxsHU4XBfQxrsgogV6QU+Ta/mWWwTUrNdrfPp+wd4kcm8rmVgj/61mJthb6ud9jmrM70fuBU" +
            "oESfFPM187QcmzTEYlLbJM0g0pj3IRWtZwzNDOfNBYicWwk5aMS1+/AcyBNbP2KVqSJZJns78sp3Dzd7Qp3fnCeBNbH1Yle4u7mb" +
            "5HeP3aPb4C7ZVlcnxwQbmLTQ1M/VMZJLemgYqMoCG9XDXwOsCdYCa4N1wLpgfbAB2BBsBDYGm4BNwWZgc7AF2ApsDbYB24LtwA5g" +
            "R7AT2BnsAnYFu4H/gd3BHmBPsBfYG+wD9gX7gwPAgeAgcDA4HBwJjgHHguPA8eBEcAo4FZwGTgcNoBE0gWbQAtrAYDAUdIAxoBsM" +
            "CooF48FEcAaYBHrBZDAVTAPTwQwwE8wCs0EQhEEEREEMxEEKpEEO5EEBFEEZVEAV1EA/mAvOBFtHDycOuwYbgq3f/NvcR4gncT28" +
            "E4xvou/77siDo05y1qg27jBzDO1OCLK43ZO0uqbZ4TngL2cvy1BoV7TVfzV7a1RBFJPt1VJS4ezJ8Iqcj+ZZ/vahBuOn5Bf6tLhm" +
            "8KH0Rb67+P2wza78yF52ivkPbhHZKqquvz4+r5ByH00uBLanAmZnwUp7/6yxxkFZBZFPoqMd+3x7k0Tgl/Vy4KS5jEV0V7XNyiun" +
            "nFIHp5cC2fxrvYZyzzoLzAPzwQBYABaCReBscA44FywBS8F54HxwAbgQXAQuBpeAy8Dl4ApwJbgKXA2uAdeC68D14AZwE7gZ3AJu" +
            "BbeBu8C94AHwEHgYPAoeA0+Ap8Az4FnwHHgRvAReAa+C18Eb4E3wFngbvAPeA++DD8DH4DPwxT/9V+Ab8D34AfwIfgI/g1/Ar+B3" +
            "8Af4C/wD/gXLQOWhClAlqDJUBaoKVYdqQbWhOlBdqB7UAGoINYaaQM2g5lAZw9vsN1YxL7uwZmn3/GLnArmtoblhldnNHIhZZqmW" +
            "UGBMit5pbukLNwdcBXExgQlKI/+1rN9+d86FJCn9VfpPuX8omDNNDfeMyi8mlkS2SZ7peAu9zhmavzlpdVxNvGKo2dwq8N25PLSz" +
            "LV2Lj8MLH4XMzfuTPdrPu4/YmjqGOGbbN2j9PT/U/tRoy7voBqF/uGfh40sOGecWbpc7hGVHM1bEZfSXzcWLEqOrEyPNfYn64VlF" +
            "vX2KoQXUCmoDtYXaQx2gjlAnqDPUBeoKdYP+g7pDPaCeUC+oN9QH6gf1hwZAg6Ah0AhoFDQaGgONhcZB46GJ0CRoMjQFmgpNg6ZD" +
            "BsgImSALZIVsUDAUAoVCDigMckLhUAQUCUVB0VAM5ILcUCwUB8VDHigBCgpKhGZASZAX8kHJUAqUBqVDGVAWBEMIhEIYREEsxEMi" +
            "JEEypEAapEN+aBaUBxVBxdBsqASaDy2AeqnnrWG4Ea5tNBqCApe95zKesxUjZ2T9xKvO+JMzM280dt/8JPW09ZJeju6irk33Fd30" +
            "TrFvpLbHrSBGuvoEljn+GvbKO7ARcR/oyIKY4DuFi4mu1t9ya9sOojRym3ewuooKy+1ia+ataNmKRdmbpmFeEZnq+G34G9U+ZgXS" +
            "y1AmfKWnLP8uvFr+mcK1Wb9T2/rXmlvgu+XJjkdmp7GjrZsjJ24RkeXMdh1w+fXxka28HeFaxmvGGp6F0CJoKbQcWgGthNZAa6F1" +
            "0HpoA7QJ2gxtgbZC26Dt0A5oJ7QL2g3tgfZB+6ED0EHoEHQYOgIdhY5Bx6ET0CnoNHQGOgudg85DF6CL0CXoMnQVugbdgG5Ct6Db" +
            "0H3oAfQIego9g55DL6CX0CvoDfQOeg99gD7+0/8EfYa+QF+hb9BP6Bf0BwqCy8Bl4QpwJbgKXB2uAdeEa8N14XpwQ7gR3BhuCjeH" +
            "W8Ct4DZwW7gd3AnuAneHk30rfDq4XmgU1S2r2MXqb423cpfG9STN5JxIE5mpplg4capaw8GarhmaBwakg2Qr9ZRzoTwuwDua4n5b" +
            "dkjNkMfy4DgqsSjvSraYnB7ZOGuC57znLzSXyFZbxRwBXXFuVTA3tSzIG4TPJjZgBeE9k6M912E5+1qxTubhl5GWsab8kdAU22Pb" +
            "tKQysZVdw0s+EkVZ6ZbEAiczLOERVyaQF3iV19VQ3nYdG5xwV21AfIovjtyO94R7wX3gfnB/eAA8EB4MD4WHwyPhUfBoeAw8Fh4H" +
            "T4AnwVPg6bABtsLBsB12wOFwJBwFx8BuOBaOg+NhD5wAJ8Iz4CTYC/vgFDgVzoAz4WwYgCEYgVEYh0mYgmmYgTmYhwVYhCVYhhVY" +
            "g3X4370gPBOeBQfgQrgILoZnwyVwKTwPXggvghfDa+C18Dp4A7wR3gxvgbfC2+Ed8E54F7wb3gPvhffBB+CD8CH4gH0kUZDwOGJo" +
            "XKnFF11cOtu4SvOaVzrrRT2PiPS+d7VR08zL8/5YSr13qavpC+yMp7vayjFHP0rn21S4l3G3N9Z53lGv9JH1BLeseKAynxgfhxX+" +
            "CDka6GG5lWmy3HeWdZcVQwznXF2jfyRkmAud88wHxPkwV2TC30ZPS+2pTjbjkc38qZmHxO728YAlqrT0R36CPmz2fRnIHpNwy/NC" +
            "7a8Ot0j6jeTTCRXyX/t/h8zxfBeO6sdsh+Fj8HH4BHwSPg2fgc/C5+AL8CX4MnwFvgpfg2/Ct+A78F34HvwAfgg/gp/Cz+Dn8Ev4" +
            "Ffwafgu/gz/AH+FP8Gf4C/wN/g7/gH/Cv+G/cBBSBimLlEPKIxWQikhlpApSFamB1ERqI3WQukg9pD7SAGmENEaaIEFBTZFmSHOk" +
            "BdISaY20Qdoi7ZD2SAekM9IF6Yb8h3RHeiA9kV5Ib6QP0hfph/RHBiADkcHIEGQoMgwZjoxAxiDbihOdOb6O3sWGjU6+2J27LGat" +
            "/3lBN9tm3wXnb7MUHIy/w3fFTne/j9sTo0ZXTbN7J3t7OnyertTlUC1khvIy6bYfdTQivloTfVm2ucE59Fl6UMIeULEFGyvbLmSL" +
            "StnARu82X5JaW4wtGaKODDlfcjlLiLqXnhD9y7bM0HVGjGCJTtUP2a6lgtzIkq4+3dk4agEmBq819ssYZiu2NjHVtCE2g+F3VFjm" +
            "l9Ak5j6RyZ9LP4GEJI9FxiHjkQnIRGQSMhmZgkxFpiEGxIiYEDNiQayIDQlGQhA7Eoo4kDDEiYQjEUgkEoVEIzGIC3EjsUgcEo94" +
            "kAQkEZmBJCFexIckIylIKpKGpCNZSDaSgwAIiEAIhuAIgZAIhdAIg7AIh/D/9AVEQmREQVREQ3TEj8xC8pAAUoQUI7ORech8ZCGy" +
            "BFmKLEOWIyuRVchqZC2yDtmEbEa2IFuRbcgOZCfSKcrA/Re8yDXTsMI70LWeumozWEdknE8emlXX0tB6Wz6XKEUFRb/xGe1tk9Zm" +
            "WBOu6fVwl3thdPvgF1kupUHaQt8SJxxpoafFHCr5Adj5Tgif/c78JXpa2tj4aZHTo2sqqakd3KK++1+I/BJ3J2R/Ul60J2ay9V50" +
            "fPxI9TfY1Pg8daJ3o/xBvobF0rXiw8LGzDb7vvpGK0N9TYxJqVvphq7z0TUKOqkA+NM8wv7DPsQDZA2H3oL58F5kH3IAOYgcQo4g" +
            "x5GTyBnkLHIOOY9cQC4il5BryA3kJnIbuYPcRx4gD5FHyGPkCfIUeY68QF4ir5DXyBvkHfIe+YB8RD4hn5EvyFfkO/ID+YX8Rv4g" +
            "f5EgtAxaFi2HlkcroBXRSmhltApaDa2O1kBrorXQ2mhQUB20LloPrY82QBuijdDGaBO0KdoMbY62QFuirdA2aDu0PdoB7Yh2Rrug" +
            "XdH/0O5oD7QX2hvtg/ZF+6H90QGoQsQVfdf3pSyW25S8cjzHquBVbKTnWkKuPh05Ejhh7RC9Jyvdm2E9HrYUa+++Z65Kvo+4yxAu" +
            "wux21jT6wDGWbdEG3yHnAed8eZ38IO5U1PjALMdTbAVWJWSrZ7Ajw7jFOc8SRkuFI9Q+WXvyJpqGQV8NWzxY8f4wJOl8dpi9YfgQ" +
            "+FO+IQ0xLydSKcBRHu9E70t45VkP5AAPXTFuAn5tnGE5azbRNxMzZ35We6v7xR75q+EvhoHoIHQwOgQdig5Dh6Mj0JHoKHQ0OgYd" +
            "i45Dx6MT0InoJHQyOgWdik5Dp6MG1IiaUDNqQa2oDQ1GQ1A7Goo60DDUiYajEWgkGoVGozGoC3WjsWgcGo960AQ0EZ2BJqFe1Iem" +
            "oKloGpqOZqCZaBaa/U8fQEEUQmEUQVEUQ3GUQEmUQmmUQVmUQ3lUQEVUQmVUQVVUQ3XUj+aiM9FZaB6ajwbQArQQjTP1osyWlKLa" +
            "yWzyUt+PyM+mW46K4RN8UV4uS2YSEkIcG+TW1rTc6YHJbN3EMmDHtC/EIsMJ/0QfU1wpbFdIhdh3eS9zFhubkvfTL4hQUT/8DoZb" +
            "HHFZubhO6y+tAei1e7Gby/4G2oUBga6ulRaKsiWkenLcSTmvoTK+i9hD8Zyjrus4u5ialtXKdNKwOOulPOXf9fVUeFHc+dwThg6+" +
            "KLET2jH/sKGzclPPKJgaT4Ln9VepgK8ILUZno3PQuWgJWorOQ+ejC9CF6CJ0MboUXYYuR1egK9FV6Gp0LboOXY9uQDeim9DN6BZ0" +
            "K7oN3Y7uQHeiu9Dd6B50L7oP3Y8eQA+ih9DD6BH0KHoMPY6eQE+ip9DT6Bn0LHoOPY9eQC+il9DL6BX0KnoNvf5P/wZ6E72F3kbv" +
            "oHfRe+h99AH6EH2EPkafoE/RZ+hz9AX6En2FvkbfoG/Rd+h79AP6Ef2Efka/oF/Rb+h39Ac6PHyDZQLtMteknTnZ8dvmrDKciN6D" +
            "bETOYvmGeDklXih0FNCh3rjwfCbqeFZIwV3oDrTPvDa1EHrhzobmYYGM1wXjDUBqhMGSu9xqjnsa94usQGm23uHFWfMKrrmup+/O" +
            "Gh8OFp+gR4UTtuc5IwxrvGHEhX+hmWcROebbakutZ/5742Pr0+hVqR6LyT22pFVYR9PAnBzrA4yN7RYnugrd9U3904+LG8375NvY" +
            "RPspemnebHMz28/wn+gv9Df6B/2LBmFlsLJYOaw8VgGriFXCKmNVsKpYNaw6VgOridXCamN1sLpYPaw+1gBriDXCGmNNsKZYM6w5" +
            "1gJribXCWmNtsLZYO6w91gHriHXCOmNdsK5YN+w/rDvWA+uJ9cJ6Y32wvlg/rD82ABuIDcIGY0FBQ7Bh2HBsBDYSG4WNwcZi47Dx" +
            "2ARsEjYZm4JNxaZh0zEDZsRMmBmzYFbMhgVjIZgdC8UcWBjmxMKxCOyE8SEU5rvv14uJ4IAtxrrWFhT13J2T+NacEFPV0jX0msVg" +
            "rwFUy9kamRNzD3G6ClwLDPmp5Yivrkep0QU59pvUW8/nhMtAQeF58GPoRttba7/kqeahlgXOP/JaYmzwEntGtNne3QZBpmibc6l7" +
            "nuuh1e066lzreW0rhZ5QObmzIh8Jgxxr7DXdz9S3hN2eAy83voza7RyR1MZqgg+kT0j4mzMg52vcZrNuuJS9N3wxlMUYHKNnE6ZI" +
            "LAqLxmIwF+bGYrE4LB7zYAlYIjYDS8K8mA9LxlKwVCwNS8cysEwsC8vGcjAAAzEIgzEEQzEMwzECIzEaYzAW4zAeEzARkzAZUzAV" +
            "0zAd82O52ExsFpaH5WMBrAArxIqwYmwONhcr+ae/BtuE7cR2YVewR9gr7DtWFa+Nt8QH4oPxofgwfDg+Ah+Jj8JH42PxCfhEfBI+" +
            "GZ+CT8Wn4dNxA27ELbgVF4o6xdDJsfaK8RPc70JeuRJdFyPrB2j7cRcf3IafQi7U44PX03GeEPU2MyOsVsIT1xu4TiDVPCell/Lb" +
            "fUy8EFMRP5D6OLlCZl7ir/QTkWf8jTwzfJHujRZXehnCa3zsmJF7PXWu74LFZPga8OVj7AmgJ9rGPNN+IFYmYOSF9/2/Mqut5kLr" +
            "sgQy/UzJe/hb+k6wXkrFTIPnVO6iOcNAkbbRtWyNEoYbROt6ywiAs3axCCbZeM4YgjtwJx6OR+CReDTuxmPxODwe9+BJuBf34Sl4" +
            "Kp6BZ+HZeA4O4BAO4wiO4jhO4BRO4wzO4hzO4wIu4jKu4jrux3PxmfisfweOAbwAL8SL8Nn4HHwevgBfiC/Gl+DL8OX4Cnwlvgpf" +
            "ja/B1+NBQRvxTfhmfAu+Fd+B78T34PvwA/hB/BB+BD+KH8OP4yfx0/hZ/Bx+Hr+AX8Sv4Ffx6/gN/CZ+C7+N38Ef4A/xB1knoZnI" +
            "Yu+WwGwLnfnc9txoIzbQd/TU/OORzaNLfY0jnXGDyD95U6N3pR7E1iDHzWTCeiSFam/g9LO5WPwaQwVleewU4oapIOtM2mPnbj0+" +
            "hTNQse78K5FFcY0sB4RjqQstNTP6ZhZ4vgINC/oZdvrvzDnpu2kerbawnXFtyHhPfwkwpQfzBhiL8VPmf5ehgdXhXOET6yPDnOQq" +
            "mZsSkwC9yJHV2NI+e7Tvo8dnLiqdShTZhsF7oUf4U/wZ/gJ/ib/CX+Nv8Q/4J/wz/gX/in/Dv+M/8N/4H/wvXpaoRFQmqhBViZpE" +
            "LaIOUY9oSjQjWhAtiVZEG6Id0Z7oRvxHdCd6ED2JXkQfoh8xmBhCDCNGEKOI0cQ4YjwxkZhETCYMhJEwEWbCSgQTIYSd+NeSQTiJ" +
            "cCKCiCSiiGgi5t9SxE3EEnFEPOEhEogkwkv4iGQihUgl0okMIpPIIrKJHAIgQAIiYAIhUIILMPYHrokBJLF8WNnYi3CtlKmBJZTL" +
            "yhb6I8XUje5Yq5Ej58wqUYA+BW/VMSpeEpnCgMFREwI9XJnFDWy38xYaD8fFhceEN8DNXE+vHMVnPEr+iz0Jb+ae4XySnGVNM8xz" +
            "x2XNdyXrHY3nDUu8W7AdcgtmB2/Hh/rb5S+H5xd/E4YzzXxc8S1McOwsmZ1RBqA4bzFV3Cykke2kPdWwpCTEekyvQs7MmVn0hruf" +
            "XI/9Fe+K6ZaCESRBESwhEBKhEhqhE34il5hJ5BH5RAFRRJQQC4klxFJiGbGKWEdsJDYTW4htxHZiJ3GYOEocI44TJ4iTxFniHHGe" +
            "uEBcJC4Rl4lrxF3iHvGAeEg8Id4Qn4mvxHfiJ/GH+EsEkWXIcmR5sgJZiaxMViODgqqTDchGZBOyGdmcbEG2IluTbci2ZDuyPdmB" +
            "7Eh2IjuTXciuZDeyO9mD7EX2JfuR/cmB5GByCDmUHEYOJ0eSXZSZVDf6Q3Y97/Wo3XS3jAp00/ybSTdzjuSlWMvSM83DIxVlkDrJ" +
            "sDKj2MMmZOdWKYhNm++tkjMzbHT+2SQN7xR/zrndURz2LP9r/itDdaaIWTXjbnav/GYZSxKinD1zinNjCm4hX/XmSoeoDOQaeFg8" +
            "5W3OH3GOiTye0DrnM5Zvnm4+bukSVgF3FVylzrqZnHPsBXBIclFkkaMO60ut493r2pttjFsb/Tu/Znwp367kdV4NG2r7TwFiR5Gj" +
            "yTHkWHIcOZ6cSE4mp5MG0khayBDSToaSTjKcjCAjySgyhnSRbjKWjCcTyBlkEuklU8h0MoPMIrPJHBIgSZImGZIlOZInRVImFVIl" +
            "NdJPziRnkXlkPhkgC8gispgsIUvJeeR8cgG5iFz8T38puZxcSa4iV5NryLXkOnI9uYHcRG4mt5BbyW3kdnIXuZvcQ+4lD5GHyaPk" +
            "MfI4eZI8TZ4hz5LnyPPkBfIiCcbW4drMmEM+AxJjbbO3u7p5VtLLQq+VrPS2TrnjnBaopkSln/McdcWkLzcccZxOmhW6Jj448q4l" +
            "OKaz5012fI4nfQL01/XCZrLNy1vobx62EWvoHWvIdtQmJjns1oFZewInQlq765BI9Pf8Kz6XjSxizc/DfhNrHPUKupoee4eF33VF" +
            "G0daYbKif0dyN/aYKzNyD7A5FnZ/jmochue2KhkZbnSPIVBncvCU/On5rG9Z9D3PnfTbZtJ5ibxMXiGvktfI6+QN8iZ5i7xN3iHv" +
            "kvfI++QD8hH5mHxCPiOfky/JN+Rb8h35nvxAfia/kF/Jb+R38gf5m/xLlqMqUZWpKlRVqhpVk6pF1aHqUQ2ohlQjqjHVhGpKtaBa" +
            "U+2pDlRHqhPVhepB9aGGUMOo4dRIKihoFDWaGkONpcZTE6hJ1BRqGjWdMlAmykxZKCtlo4KpEMpOOSgnFU5FUJFUNBVDuSg3FUvF" +
            "UfGUh0qknrrueJ3pPteavN1YPdLqm2MuH5XpWGGpG53hCMSbuNKsru4nMW+RH/ITW6ekDiWbki6zwbZs0yLvjOBN6n/pDSIbRA/I" +
            "PO2a6Z6WXhg1NnmELyguNOVa9jngV7Ytq73lptVqKIncH9eVuELMdnG2zpY1qapwXr3vBWw3iO/2T4JNnRGYnptonO3dGnwkuxew" +
            "zPU9VUvxRb1ibiQgwFd4GVnNYyzxuNcBKfa6wOAC0LXSJVj6Z15NmkElUV7KR6VRWVQ2lUMBFEwhFEGRFE2xFEfxlEgplJ+aReVR" +
            "+VSAKqZmUyXUPGoBtZBaSm2gNlNbqB3UTmoXtZfaRx2gDlKHqSPUceocdYW6Tt2gblMPqKfUM+o59YJ6Rb2m3lDvqA/UR+oz9YX6" +
            "9k//B/WL+k39of5SQXRVuhpdg65N16Xr0Q3pxnQTugXdkm5Ft6bb0G3pdnR7ugPdke5Cd6V70L3oPvRAeig9nI4NHkFuyFqTPdh6" +
            "J+unaXS4Vz4KG00T0wuKrxWWTXmQmQDysYtzfrlyC7up+22hhMUww/6dqsFkRL42f8k8JBvDY+y/vHzhhLB+wLjZL/V8JMRidv3I" +
            "O2Lg/pX6Pac3MJfs/Tzl7Mnx8b7eyu34OqmtPEOSGiY0de10lDMcMldMueDRvdnmkwkTHZ6k+KyaEbVJU+nVuEngaDC3OEelwiMN" +
            "ZYw9bWZHdSAhpL73kF4uCvU+9K6U/e4R9Eh6ND2GHkePpyfRU+ip9DR6Om2grXQwHULb6VDaQUfQLjqVTqPT6Qw6k86is2mQhmiM" +
            "xmmCJmmKpmmG5mmBlmiZVmiV1mk/nUvn0fl0gC6gi+hiei5dSs+nF9AL6UX0YnoJvZReRa+m19BBQWvpzfROeg+9lz5AH6QP0Ufo" +
            "Y/Rx+iR9mj5Dn6PP0xfoi/Rl+ip9nb5B36Tv0A/oh/Qj+gn9lH5Gv6Rf0a/p1Ojhvqz0eJeWdzhvrHW/jsF3DR0VzHCpZH3exrzp" +
            "lvAUt3+8r59SJ3RaROukyUkrPE6bjVTwotCB7JCoBa6JMwbnp8cx0XEJS3NshmXGpxGFBatir+Gvw88aVaiSpTxd39AzmoaW5G02" +
            "bjA8AftlPrJspy7E7gZvO0mvpQDW23pHmHBrheQzsZnxvbyHo3MKv8pc5LDMHOgk2Niw3l8uc4z3RsjU3MNeWR1iPcJ9iF+rTQpP" +
            "K26d/IZ+S3+kP9Gf6S/0V/oH/ZP+Rf+h/9JBTFmmAlOJqcxUYaoytZm6TD2mPtOAacg0YpowTZlmTEumFdOaacO0ZdoxXZiuTDfm" +
            "P6Y704PpyfRi+jB9mX5Mf2YAM5AZzAxhhjIjmJHMKGY0M4YZy4xjxjMTmUnMZCYoaAozlZnGTGcMjJExMRbGytiYYCaECWUimEgm" +
            "iolmXEwsE8fEMx4mgZnBJDMpTCqTzmQyOQzIwAzCXLEOCJNLF6o7rZXtSwvHembnHvcmmE9kfXStSh9kmWsZguelDsrOtE4p2ZqY" +
            "DOwLXBcW4QPSDqaJ5oueR5mPQhvHbQ1ZLmcXpbouY9+jX6e+Ct1v2GE4HfW04KdhkVzOIjlWYjbXacPjuJquQfRxxk2rfF7aluTt" +
            "zgtYgfm4+5JHJAbTDYS6ZshJOdbrGYYIb5y5g5ii9whMYSMza+e/y1/ie0z1jpoZW9fXmUkmD86JDHWqVQz7rSiDMThDMCRDMwzD" +
            "MhwjMSqjM34ml5nJzGLymHwmwBQyxcxsZi5TwpQy85gFzEJmEbOYWcIsZZYxy5kVzEpmFbOaWcOsY9YzG5nNzBZmK7OT2cXsYfYx" +
            "B5iDzGHmCHOUOcacZE4xZ5izzAXmEnOZufpP/xpznbnB3GRuMXeY+8wD5hHzlHnGPGdeMC+Z18wb5i3znvnAfGQ+MZ+ZL8xX5hvz" +
            "nfnB/GR+M3+YILYMW5ZtaXTHmRMuBncy1I8tLk5yHQiLykynlvveJDw1aXRZYJRnsKXIux7baYoLjkxzwpb4ExkvqcmetPDWFjQt" +
            "SXjxbwzI4dgYdSPJBAd7J7p64DND2xsnBBvVafFVDU3DPwoLEgzuGtDTVJX6YflSUCf8mW2z/zTmckxRj3LVqRpUvDoutny4OUb0" +
            "jQD3yAOBvlmwbZBxpfbe1zrsMBYJCt75zuywpll7CENMo+R3oa2yOmSlp0+0fsTKseXZCmxFthJbma3CVmWrsTXYmmwttjZbl63P" +
            "NmAbso3ZJmwztjnbgm3Jtmbbsu3Y9mwHtiPbie3MdmG7st3ZHmxPthfbm+3D9mX7sf3ZAewIdiQ7ih3NjmHHsePZCexEdio7jZ3O" +
            "Glgja2LNrIW1sjY2mA0KsrOhbBjrZMPZCDaKjWZjWBfrZuPYeNbDJrIz2CTWy/rYZDaFTWXT2Aw2i81mc1iARViUxVmCJdkyOTez" +
            "Ey23iHb2ypG9HW/Sd8fhyVflQeFp3Gjrx5w/ri9x+wx3CwmuxHlE/mB9kIMbDeHZxScdtaKGgC9DGxr+emTDa9csqYV/r6Vn/K1g" +
            "b0hZ/2WDajyRm1pUy1s2cmz0IucR8bI8IG6qK1AkOP86BXeP4KvWjtmo+T92gWdjgpQ00zVLv2StS5336VnxBoOa6ixNW8vmxl+P" +
            "T8eD+NMlrUsjw3t63ul1EqI8NVxXIDZ0S2RqXO8UiqVZjhVYkZVYmVVYldVYP5vLzmRnsXlsPhtgC9hCtogtZueyJWwpO4+dzy5g" +
            "F7KL2SXsUnY5u5Jdxa5m17Mb2I3sJnYzu4Xdxu5gd7K72N3sHnYvu489wB5kD7GH2SPsUfYYe4I9yZ5iT7Nn2PPshX/6l9gr7FX2" +
            "GnudvcHeZG+zd9i77D32PvuAfcg+Zp+wT9ln7Av2JfuKfc2+Yd+y79j37Af2I/uJ/cx+Yb+y39jg6IGWGoQtNlXoklUhsl7CJ1fz" +
            "glPW4elllH7emJyaUA/bqhyosDn1SQ4G6nv2p66Ny48dENIiej/4zdrCACdxxA/nw+CbIUOMw4zpRR8jMM8gomw0VVjGLzt3yZ/l" +
            "5rGh1J3Y38Fnqbjcq8bWaCt/KfLRZA5dm7zXeVymCSB3DlMAo5wc0AOPsYvFGkCG26Ex/qWBKNDhjHJXg88zqxMqBnfBa2e2Rcvk" +
            "j3JNC71ioJ2gwxb6nf3B/mJ/s3/YIK4MV5Yrx5XnKnKVuMpcFa4qV42rztXganK1uNpcXa4eV59rwDXiGnNNuKZcM64514JrybXi" +
            "WnNtuLZcO64914HryHXmunLduP+47lwPrifXi+vN9eH6cv24/twAbiA3mBvCDeWGcyO4kdwo7l/alhvDjeXGceO5CdxEbhI3mZvC" +
            "TeWmcRbOygVzIZydC+UcnJML5yK4KC6ai+HcXCwXx8VzHi6BS+RmcL6Mlu6pWi3tDHGJWuV6Z33njczt6igTneqdbp8S21Xtlv08" +
            "2WknZrzL8qV0Vyor8fa3STOFjcAC93fr6tRYb2ho19iyofcSZpO1g68gjU07tFO+UvVlqu6e7buU/AQrz4xNKOe/5ssOLJPtDjD9" +
            "EYuRu7IkaW2CzdJWq5N/zl1YOE5Dgq3Gv/F6yOXofN9Yy+TwLo6fvqTQXlnNs7zR9akJZB13jOeBPiTno9pP3Z/XMJK1/mc7mOrj" +
            "UrhULp3L4DK5LC6by+EAjuYYjuU4jucETuQ0Tuf8XC43k8vjAlwBV8gVccXcbK6EK+XmcfO5Bdxibgm3klvNreE2cBu5rdw2bju3" +
            "k9vF7eb2cHu5/dwB7iB3mDvGneJOcxe4i9xl7gp3lbvB3fqnf5u7x93nHnAPucfcE+4p94x7wb3kXnFvuc/cF+4r94P7yf3ifnN/" +
            "uTJ8eb4CX5Gvxlfna/K1+Np8Hb4+35Af5f0aGW5abVgdOcQ9kWrqNyUk527MqW67lRcb9RjKThjvtsB3sZtZOaZ8Vz9HLf8380GQ" +
            "hP6EzIyq76d80eGt7LVtNvP05Achy9yzCnGyAd9VDPK3tKWE7yOvuEJdvcn+JaMCycVIcffExY6LrhHBDd1Hbde5Yb5yYU8y5wgz" +
            "kho6pik9o7Dk5Rlo4SDD11TFWQAMd4fFB7JPRs92Tg6rZAgmZ3jljPkG0WPGiagfcc0816IYR5mwJnwzvgXfim/Nt+c78p34znxX" +
            "vhv/H9+d78n34vvwffn+/AB+ED+YH8IP44fzo/jR/Bh+LD+OH89P4KfwU/npvJE38Wbewtv4YD6ED+XDeCcfzkfwkXwUH8O7+Hje" +
            "wyfwifwMPon38j4+hU/j0/kMPosPCsrhAR7kIR7nCZ7kGZ7jeV7kJV7hNV7n/XwuP5PP4/P5AF/IF/HF/Gx+Dj+XL+Hn8fP5BfxC" +
            "fhF/OmJNVJr1ScFtfXzCp5CewXejhximp3zCjlI1mUuOVsauxhHhq7CunqZshs2YdZCggo2zpxu7J9dTqoSnxiRZW2V3SZY4Pu5n" +
            "/nZsqK0vVBV9k38/eD/+JrOFuxE/3zcXquOaH+ex3nfT3pcR4bZledMMMd5X8tTwe3FzqKUJI2z9bCeT4pPyDGPck6wtqRrGNcZI" +
            "e1XXn0BsfGL6X8t8S2n0W7l+fFGa34OLFuB3Tmr80JBBtjb5UPpifgm/lF/Or+DX8Ov49fwGfhO/hd/Kb+O38zv5Xfwefi+/nz/A" +
            "H+QP8Yf5o/wx/jh/ij/Nn+HP8uf4S/xl/gp/lb/GX+dv8Lf42/wd/i5/n3/AP+Qf8U/4p/wz/jn/kn/Fv+bf8u/49/wH/iP/if/M" +
            "f+G/8t/+6f/gf/K/+N/8Xz5IKCOUFcoLFYSKQiWhslBFqCZUF2oINYVaQm2hjlBXqC80EhoLTYSmQnOhhdBSaCW0FtoJQVBKdPVI" +
            "MXou2cBxK5pJe5u6ItnkJdKZGauF7pHRho1hc4If5jXy/USKArVcRzAtB+PaWVsWBHQ+/n74POPr9GqGJdZajno2wt05f5L5umHO" +
            "nEXYNlt71SYMpD7ka76OUafCRsQnBtZl9MjYa4VItmg+vsKZEzAF9mLfshdYs/OLitbD48TQ5BjDJTwOfCJ/jD5tW2kAC79GxMw4" +
            "a6pji1E6MRFA+YIplje2hSFB+YJvs/OIzxrfXuggdBQ6CZ2FLkJXoZvwn9Bd6CH0FHoJvYW+Qj+hvzBAGCgMEoYIQ4XhwghhpDBa" +
            "GCOMFSYIE4VJwmRhijBVMAhGwSSYBYtgFYKFECFUCBOcQrgQIUQKUUK0EC94hBmCT0gR0oQMIVPIErIFQAAFSPiXXBIQgRBogRN4" +
            "QRQkQRE0QRf8Qq4wS8gT8oUCoVAoEoqF2cJcoUQoFeYJ84WFwmJhibBUWCYsF1YItcIjnG0SAgQQXAeeFGdLnG2YmGTg5QKjtZV7" +
            "SOwK/5y4/URtpci8LgGwfuePxRzy/vS2VczhK9i1VPX8dkmz9XVxP6MORt03jhdaxceRXTJ+RGea61hkuytqgX+aMDMXiDR6OkVf" +
            "dIwzfzF/IypbQe+hgJRWx/jGWIIP9xwOrpy/DwwID7HS0OquoIIwrnEIXOiP2iYfYuy5162v4/TI8KzY6GQUD3uBvcYS9aXBC52r" +
            "ok/GMRmrhDXCWmGdsEHYKGwSNgtbhG3CdmGHsFPYLewR9gr7hIPCIeGocEw4IZwUTgmnhbPCOeG8cFG4IlwVbgg3hVvCbeGOcE+4" +
            "LzwRngrPhRfCS+GV8Fp4I7wVPgifhS/CV+GH8FP4LfwVgsQyYjmxvFhBrChWEiuL/2aMitXE6mINsaZYS6wj1hcbiA3FRmJjsbnY" +
            "QmwpthJbi23FdmJ7saPYSewsdhH/E7uLPcSeYm+xj9hX7C8OFKv43dldcm5gmQWz2XhnJvQiMEo4adHTVkS9insg/3SmFN+PEJOc" +
            "3tXyWrmq/7AuW3e5OpZ0Lxll62bYTTnS53ANIxzCWt/hwHlbsWGLXCVtt61K4G7qd9+57A6G+kBdfnn4l8ggaU5hzYCWutc7zrHc" +
            "PSxnulA/JYPqFXo5TbE2BfYHygTHR/VK2+RsqijFdFIPR8+Sp2CCx+tKMc7PkvBqvr6BTt53hgtZsHlgwogUwp9KBhzZmYPEweIQ" +
            "cag4TBwujhBHiqPEMeJYcbw4QZwoThIni1PEqeI0cbpoEI2iSTSLFtEq2sRgMUS0i6GiQwwTnWK4GCFGizGiS3SLsWKc6BETxERx" +
            "hpgkekWfmCymiKlimpguZoiZYpaYLeaIgAiKkIj800dFTCRESmREVuRFQRRFSZRFRVRFTdRFv5grzhRniXlivhgQC8RCsUgsFmeL" +
            "c8S5YolYKs4T54sTYzuFx/lzoXbKDccqW9C/IjxSDCJ6JRpCBhAD08/kbjFHGbIKA+6mhi/Wj/FTyeaODb4gw/fQodYr7vd5c41V" +
            "jW7BXzjQYff/BF8Y3hG5WZR3jvOZIyKqQiLJNTV9iHAYHuY8NkBUrqtefK4fDN9rAKOOkIP8DLEya4nhklAr5nDSkajJhhPZC5If" +
            "ymvkqsp5uWzUL/wUfgbrTyfR90K2Jn0s6Bf46Whl+5L30nfYmVw0OLxBlD+wQFwoLhIXi0vEpeIycbm4QlwprhJXi2vEteI6cb24" +
            "QdwobhI3i1vEreI2cbu4Q9wp7hJ3i3vEveI+8aB4WrwoXhIvi1fFa+J18aZ4W7wr3hPviw/ER+JT8Zn4XHwhvhJfi2/Ed+J78YP4" +
            "SfwsfhG/it/E7+KPf/o/xV/ib/GP+FcsI5WVyknlpQpSRamyVEWqKlWTqks1pJpSLam2VEeqK9WT6ksNpIZSI6mx1ERqKjWTmkst" +
            "pFTre6r3jMyw1JK8yM749n81Rh0YDz2RP6O71GPZaVGBQi/QOv6u7bHLbTxIHsvaFnk6UFX7zum2j17FN8iLRx+1dM5CIxsb50U/" +
            "jWof3jtrjX9f3vb07d5ByZNzq3hOWj9azcbjue/lY1Yk8oD+yKcZDmRziZFc05iKlMN4xzjCj8ypEtMiuX4yGxAMvcOeBWoa8PDt" +
            "IO98Le/GxYy7dpna7y9jm+jfGfwifH5U5Zg+Se/TNxCi1FJqJbWW2khtpXZSe6mD1FHqJHWWukhdpW7Sf1J3qYfUU+ol9Zb6SH2l" +
            "flJ/aYA0UBokDZaGSEOlYdJwaaQ0ShotjZHGSuOk8dIEaaI0WZoiTZWmSdMlg2SUTJJZskhWySYFSyGSXQqVHFKY5JTCpQgpUgoK" +
            "ipKipRjJJbmlWClOipc8UoKUKM2QkiSv5JOSpRQpVUqT0qUMKVPKkrKlHAmQIAmWEAmVMAmXCCnTd9F5WWAKkxRfcd+SqsmLzGPN" +
            "C+2kUGr95M7XX4eE2iraR2b4kxvjt/Tz1MiYztGuwLv4JZikHlQX520MX4RU9iyJrhBoTOQanvqDrAmB0eZzeiYbkRsc/7kg2NnC" +
            "OggY4xmecNyGpa5zorpq7mxfb6v774A7Uh2r1iK9jM9/F/lr/sku9DyPm5+yiCO1GSGt/VR2durjtHbqc1cTy2/vMLVmdEmoFvMn" +
            "Plo1uDYGt0vu7vHopERJtMRIrMRJvCRIsqRIqqRJuuSXcqWZUp6ULwWkAqlQKpKKpdnSHGmuVCKVSvOk+dICaaG0SFosLZGWSsuk" +
            "5dIKaaW0SlotrZHWSuuk9dIGaaO0SdosbZG2Stuk7dIOaae0S9ot7ZH2Svuk/dKBf/oHpUPSYemIdFQ6Jh2XTkgnpVPSaemMdFY6" +
            "J52XLkgXpUvSZemKdFW6Jl2Xbkg3pVvSbemOdFe6J92XHkgPpft53/I751RIWJYo26YbtqUek0Nj5TjWyUBDTM+cO3PuJ4FSIbLH" +
            "ezZ7eVyB3j0iOHwQVzkh2trYdR1yJv/GWs24B6VG9U1pHaW4l/lCPJUNtSM7qlcN+4h+2XMCN13d4zHXLm+W6klLxCeYeeKVNdlf" +
            "6Ppge8cV6RWIRvmN2Ou6w3c6ozSuVU75rE7AT7KlKuQtMeZ7tmedkCsV9HRPzO8f2Ma0c4/OIaPepYuG+tGZcW9d7qSRcY+kx9IT" +
            "6an0THouvZBeSq+k19Ib6a30TnovfZA+Sp+kz9IX6av0Tfou/ZB+Sr+k39If6a8UJJeRy8rl5PJyBbmiXFmuIleVq8nV5RpyTbmW" +
            "XFuuI9eV68n15QZyQ7mR3FhuIjeVm8nN5RZyS7mV3FpuI7eV28lBQe3lDnInubPcRe4qd5P/k7vLPeSeci+5t9xH7iv3k/vLA+SB" +
            "8iB5sDxEHioPk4fLI+SR8ih5tDxGHiuPk8fLnSKPZp3375fnUnM9PeN62xrzj3MWEGXJ0d6phqPYNOJTdo3EQJLHNczEGEfZK7ld" +
            "SXvUF9Zncduwq1FN3VvdH8lPZDLePPJ6+AALFP8cbAp1VotSL2XdSd7pnQl1NxzOvhdVmpcjHMNOg3uJ07kfDI2MragE252IPr5T" +
            "8mIkUy8kmkbOtK3PLnIOi19UfC+ja8JNrrena8Y3+aZc2/8duvmvGPeQa3lO75ChBjvz3rPcso/roX7LM8MT5InyJHmyPEWeKk+T" +
            "p8sG2SibZLNska2yTQ6WQ2S7HCo75DDZKYfLEXKkHCVHyzGyS3bL/z4x2SMnyInyDDlJ9snJcoqcKqfJ6XKGnClnydlyjgzIoAzJ" +
            "sIzIqIzJuEzIpEzJtMzIrMz90+dlQRZlSZZlRVZlTdZlv5wrz5RnyXlyvhyQC+RCuUgulmfLc+S5colcKq+S18s75aPyOfmFXEVp" +
            "qRiNz7wRIFw8y9U1/bernqEh4NXXxYapR+DEBCbysMA5SmLfhG5Jr5nYIf+3HqpG24PwisoR82T3dZfVOi2hbWYZelruuOBROUjq" +
            "FB9oXmYbp/51nEw+5At3dkMvGVDkYrLJ+YKskWx3lpt9OaGrVuD8hQ2N3oxt96eqRsdp911wo2qxno0LAQ/LQwOHsJ15FNYvRMwN" +
            "8szAq4Zn+TvHP4kwGe94wkzhRpN9aeT/87qDlMHKEGWoMkwZroxQRiqjlDHKWGWcMl6ZpExRpirTFYNiVEyKWbEoVsWmhCh2JVRx" +
            "KE4lXIlQIpUoJVpxK7FKnBKveJQEJVH59ytTkpUUJVVJU9KVTCVLyVZyFFhBFFTBFFwhFFKhFUbhFF7594pWkRVV0RRd8Su5ykxl" +
            "lpKvBJQCpUgpVmYrc5S5SolSqsxT5isLlIXKImWxskRZqixTlisrlJXKKmW1ohqqG0aZaxv+Ro63NjAUGloa+sz2OhNDOht2gCMN" +
            "DawTDd0dQ9OTrbW9d0MeEQVFF5OwnEalAwylhtql4YZEwyyDQDmd3uBaIYcMqnWudaF1sXWNNa4gQm1q/WztaO1hHWENV+OtbmtZ" +
            "S2VLTUt3S1/LSMsoyzRLpCXGEm5Zy6AWykJa/JZZFspsw3caDhqOGw4YnhnuG14a7hiaGT8a2hpjjZ8NHYydjFWM3Yz/tg/GQXFh" +
            "xgjjGmWtsk5Zr2xQNiqblM3KFmWrsk3ZruxQdiq7lN3KHmWvsk/ZrxxQDiqHlMPKEeWockw5rpxQTiqnlNPKGeWsck45r1xQLiqX" +
            "lMvKFeWqck25rtxQbiq3lNvKHeWuck+5rzxQHiqPlMfKE+Wp8kx5rrxQXiqv/um/Vt4ob5V3ynvlg/JR+aR8Vr4oX5Vvynflh/JT" +
            "+aX8Vv4of5UgtYxaVi2nllcrqBXVSmpltYpaVa2mVldrqFFGu7GPcbgx25hpzDWKRtqoGzEjbFxhRIyrjHnGJ8ZnxhfGw8YbxofG" +
            "W8bzxrvGb8Yupmmmj8b/TLVMPUzdTX+MzU3VTR1MnU2Yaawp2DTJZDB5TbBpsWmpablph+mKqaL5temV6YnpjamSuZr5tmG4N9QY" +
            "ZzxjnFc6wZuJJJt/RxwvKSwizfUd3y01rJWk2taX5iaOYPM8Q4h5oyFZWCRsNtQnLwgE2M9ZTtiGrzSvN+827zLXVGuptdU6al21" +
            "nlpfbaA2VBupjdUmalO1mdpcba2aVYtqV6PUODVBTVRnqF41WU1R09R0FVBBFVJhFVFRFVNxlVAplVY5lVcFVVQVVVU1VVf96kx1" +
            "lpqv/guNq4VqkVqszlbnqHPVEnWeOl8NClqgLlIXq0vUpeoydbm6Ql2prlJXq2vUteo6dYO6Rd2qbld3qrvVfep+9YB6WD2qHlOP" +
            "qyfU0+o59YJ6Ub2kHjUHzAvMi83z5CXyUnmFvEneLG+VD8gH5ZPyWfmMfEG+KF+Sr8jX5OvyLfmufE9+JD+Tn8tv5HfyR/mL/F3+" +
            "Jf+Vg5SySnmlklJdqaXUUeoq9ZUGSkOlidJMaay0UFoprZU2Sgelk9JV6ab0UHoqfZS+Sn9lgJJohawtAm0DbQK9A10DwwPDAmMC" +
            "kwO2QFTAE/AG0gOZASGgBgoC6wIF/tn+uf4i/yr/fP8m/0b/Fv8O/2X1mnpdvaXeU++rD9TH6hP1qfpcfa2+Ud+p79UP6if1i/pL" +
            "/aP+VYO0MlpZrZxWXquoVdIqa9W0GlpNrbZWR6ur1dMaaA21RlpjrYnWVGumNddaa2209loHraPWSeusddO6a720f6VXWj9tgDZQ" +
            "G6QN1YZpI7SgoJHaWG28NkGbpk3XDJpRM2lWzaYFayGaXQvVwjSnFq5FaJFalBatxWguza3FanGaR0vQZmhJWrKWpm3zr/Of9R/2" +
            "7/Gf8x/yH/Vf9D/xP/Df8l/13/S/9L/1//GXz22b2zK3XW7v3J65g3PH5k7IrWEZ41hgWWVZbdlj+Ws7Z7lieWe5a32TdjrnU+Rn" +
            "8y9zz9lbrGWiwrLeRkyzL7fP//dwdFfo4dDzoV3s/9m72vvaB9t72Hvaw+1D7WPsiXbWnmTn7IgdtifYffZse4Z9tX2RXbFvsJ+1" +
            "L7Vvss+yz7Nftl+z37Bft1+wb7N/sr+1f7M/st+2Z2hZWo4GaKAGabCGaphGaJRGa4zGaYImapIma4qmapqWq83UZmn5WkAr0Aq1" +
            "Iq1Ym63N1Uq1edp8bYG2UFukLdaWaEu1ZdpybYW2WlujrdPWaxu1TdpmbYu2Vdumbdd2aru03doeba+2T9uvHfinf1A7pB3WjmhH" +
            "tWPace2EdlI7pZ3WzmrntPPaBe2idkm7rF3RrmrXtOvaDe2mdku7rd3R7mr3tPvaA+2h9kirFloj9Lf9tT0otGVok9Bxoa1D40K9" +
            "oWSoGFocSoQuK2pS+jcGpFAKp3RKopZRDKVRuVQBVUStpLZRe6h11DHqBPWQKqS2Umuok9Qpaj+1nNpEzadWUKXUIeoMtYi6T1Wh" +
            "v1KPqFp0JfoW9Ym6QF2jqtM/qYtUHbopXZGuTzeg71GXqea0mXbS4XRleiY9jO5H96Zn05F0T9pIT6TH0lH0KLoRHU13p4fQfel4" +
            "Oo5+rD3RnmrPtOfaC+2l9kp7rb3R3mrvtPfaB+2j9kn7rH3RvmrftO/aD+2n9kv7rf3R/mpBehm9rF5OL69X0CvqlfTKehW9ql5N" +
            "r67X0GvqtfTaeh29rl5Pr6830BvqjfTGehO9qd5Mb6630FvqrfTWehu9rd5O/7fi1DvoHfVOeme9i95V76b/p3fXe+g99V56b72P" +
            "3lfvp/fXB+gD9UH6YH2IPlQfpg/XR+gj9VH6aH2MPlYfpyfQzehE2kvPoH10Mr2OBuiN9CZ6Hr2CnkXPoVkaobfQy2mU3kbDdCFd" +
            "Qi+jd9C76P10GeYxfY2uFNqYqcbcpn/TV+jmzCCmDlORuUTfpWsx5Zhv9Hf6BX2Y3kd3ZN7R9/8NLjYzYYyDyWB4RmAgRmQAZhgz" +
            "gUlkshmF0ZjejI/Zz5xmzjFPmN3MReYEs5fZwdxj5jPbmU1MAfOYechUZ2tkDWLfMYPZVuwQdrw+QZ+oT9In61P0qfo0fbpu0I26" +
            "STfrFt2q2/RgPUS366G6Qw/TnXq4HqFH6lF6tB6ju3S3HqvH6TN0Qlf0mfpcfZ4+X1+gL9IX60v0pfoKfZW+Wl+jr9U36Bv1Tfpm" +
            "fau+Td+h79R36Xv1ffpB/cg//eP6Cf2kfko/rZ/VL+hX9Kv6Df2efl9/qD/VX+lv9ff6B/2T/ln/ov/Q/9feXW611TxuH6fu7u7u" +
            "7u4uJLRoghMIGgKBUBJoSaAlsPfM1rFdd3f39q67u7t7qf05iefFb61nDuHzctbM9/pV+Lvwb+G/wnJcea4yV5WrxdXh6nM+OYNy" +
            "/s37Pc83Z3xOVE5YTlBOes7i1FE5STn2nKU5K3PcOYU5aTnrc0hOTs6unB05G3Mu5xzKuZPzL6edq4yrg6uua7Drb1B5w2DfEb79" +
            "nHpfP9/ZvtW8Wwa0Cegc0Dtgckh0iBayJ+RUyK2Q6yHvQlqGfgsZEDopdFToutBvoYmh6aEFoVtDY0PXhs4PNYWuD90b+in0R+iD" +
            "0H+hR0PvhZ4LnRl2PHR/6JiwEWGVwhqFNQ+rHNY2rEVYUNi8sNgwKawB15hrxbXm2nDtuPZcB64j14nrzHXnenA9uV5cb64fN4Ab" +
            "yA3hhnHDuVHcGG4sN56bwE3kJnGTuamcjtNzPpwv58cFcIFcEGfgjFwwF8ZFcJGciYvmYjgzF88lcIlcEmfhUrhUzsalcemcncvg" +
            "MrkszstrHpfDuTg3l8fN5/I5D1fAFXIcBziBkziFQxzhGKdxC7ml3DJuBbeSW8Wt4dZxm7kd3F5uH3eAO8ilh+0I2xmmhu0OOxh2" +
            "Iex62JOwR2EVwtuEdw2vZLhkaGCtYTB4f/T+4/3S+4X3L++aurq6srpJupk6b51O56MbpWuhm6Xz1bXS9dRl6wRdqi5RF6ZDOqyb" +
            "p0vRReio7oJune6wbqvukm6Fbrnusu6KLkm3RHdVt0d3QHdGd1N3S3dHt0q3WrdUd1d3XndP10j/XNdc/0dXW/9Z11LfSl9NX0Pf" +
            "Tt9RH6kv1G/TT9DH6kfo9fph+un6wfrD3BHuOHeCO8md5s5wZ7lL3BXuKneNu8Hd5G5x97j73APuMfeEe8q95F5xb7h33AfuI/eJ" +
            "+8x95b5x37mfXBH3i/vN/eO8+BJ8Kb4MX5Yvx5fnK/AV+Up8Zb4KX5Wvxlfna/A1+Vp8bb4OX5evx9fnG/KN+Ma8l1cTvhnfnG/B" +
            "t+bb8G35dnx7vgPfke/Ed+a78F357nxPvhffm+/D9+X78f35gfwgfjA/hB/KD+OH8yP4kfxovp/eR2/Vp+hT9b303fUB+gX6S/q5" +
            "+k36XfpcfZZe02fqr+l5vV1/X79Pv18v6FX9K/13/Ul9M5+L+tf6N/or+mf6u/qj+vf6p/pP+s/6M/qz+hf6r/oneqGwqU95n8o+" +
            "JXxa+7Ty+av38mnn08Vnts8An1k+nX2m+IT4+PoE+Ez20fm4fMJ8En1ifOw+GT45PtBng88Vn+s+d30e+nz1ee3z0+efT+lZFWdV" +
            "mNV4VrWgBkG1g2oE9QgaFDQ4aAw/jh/Pz+C9eR2v53342bwv788H8AbeyEfwkXwUH8PH8hY+nbfzGbyTz+Kz+bn8PN7F5/Lz+QK+" +
            "kIe8wIu8xMu8wqs84SnPeI1fyC/il/LL+OX8Cn4lv4pfw6/lN/Kb+M38Fn47v4Pfye/i9xTr7+X38fv5A/xB/hB/mD/CH+WP8cf5" +
            "E/xp/gJ/ib/MX+Gv8tf46/wN/iZ/i7/N3+Xv8ff5B/xD/hH/mH/CP+X7BY0O0gX5BwUFBQflB6QHeAK4ACkgN0AJUAP4ABRAArYF" +
            "LA7YF7A2YE3ApoAlAYcCdgQcDbgU8CTgdMDTgJKBpQLbBbYN7BrYOrBpYNnARoGzA4cG9g4cEmgO9A+MDwwMjAmcFDgx0BSYHJgd" +
            "qAbSQEv+jsBjgRZDqiHb4DbkGfINokE1EMNKwzrDNsNeQ0husGFd0sakrUk7knYmHUk6lHQu6WzSpaQXSe+TXiZ9SvqS9D2phOVz" +
            "UilLUdIz/jn/gn/Jv+Jf82/4t/w7/j3/gf/If+I/81/4r/w3/jv/g//JF/G/+N/8H/4v/4/3AiVASVAKlAZlQFlQDpQHFUBFUAlU" +
            "BlVAVVANVAc1QE1QC9QGdUBdUA/UBw1AQ9AINAZNQFPQDBTn/0FL0Aq0BsURU9AWtAPtQQfQEXQCnUEX0BV0A91BD9AT9AK9QR/Q" +
            "F/QD/cEAMBAMAoPBEDAUDAPDwQgwEowCo8EY8CupnqWWpYWloqWppYmljqWlZYCljaWzpb+lh2W6ZYql+OOPxWyJt2RaGmW38X2u" +
            "tPYt6RuqRqpRqkmNVmNUs5qspqpzVKc6T3Wr81WPyqm8ClVBFVVnEB+0IEgKWha0MGhX0Lag/UFbgrw9l4IuBt0OehH0Kmh31lHD" +
            "ScM1w3lDKeM7Q2njQ8MTw19DGWNZ4yvDW8MPQwNjH2NbYyNjNWMVYwdjJ2NF4zBjC6PNmGa0G9ONI41jwTgwHkwAE8EkMBlMAVPB" +
            "NDAdzAAzgTfQAT3wAbPAbOAL/IA/CACBIAgYgBEEg+InvyAMhIMIEAmigAlEgxhgBrEgDsSDBJAIkoAFWEFK8XcBG0gD6cAOMsAc" +
            "kAkcwAmyQDaYC+aBnGJ9F3CDXJAH5oMFIB94QCHgAA8AgEAAIpCADBSgAgQwIIACBjSwECwCi8ESsBQsA8vBChBtnGOUjMi4zkiN" +
            "c43AmG/ExjfGPcZNxrvGG8bjxlvGrcbmwW2D6wS3Cv5i9AquGtwpeGKwNXhtsBC8InhH8JXgr8F3DVukl+Jr8aP4WfwqfhN/i3+L" +
            "o9qlpbJSeamiVEmqLFWRqkk1pTpSXame1EBqKHWeOiypTkgfs84cYJ5oXmLOMXNmwZxvjjKbzMnmFLPLvMp8wXzFvM783fzD/NF8" +
            "3bzZ/MB8zVxkfm1+Z95kvmx+b/5rXglWgdVgDVgL1oENYCPYBDaDLWAr2Aa2gx1gJ9gFdoM9YC/YB/aDA+AgOAQOgyPgKDgGjoP/" +
            "wElwCpwGZ8BZcA6cBxfARXAJXAZXwFVwDVwHN8BNcAvcBnfAXXAP3AcPwEPwCDwGT8BT8Aw8By+K9V+CV+A1eAPegnfgPfgAPoJP" +
            "4DP4Ar6Cb+A7+AF+giLwC/wGf8Bf8A94wRKwJCwFS8MysCwsB8vDCnBAbLvYyrGjYsfHlostHdsgtmpsp9gpsV1j+8Q2jJ0WOzNW" +
            "F9srlo+Nj2WxC2ODYmGsEBsQa4zNiA2NbRj3X+yx2HuxVeMOxD6IrRH3LPZu7M3YunFrYivHrY/tFBcXNzUuJm5znCHOFecdp4vr" +
            "GdcmbnTc/bhNcUrcg7gu8Y/ilsWtiNsXtyduR9z1uK1x5+MK4w7HaXEh8WPjx8W3jq8T/zOuW3zf+EnxyfEd4yvEd4jPi/fE58fb" +
            "4pPiM+LT4y/GV4SVYGVYBVaF1WB1WAPWhLVgbVgH1oX1YH3YADaEjWBj2AQ2hc1gc9gCtoStYGvYBraF7WB72AF2hJ1gZ9gFdoXd" +
            "YHfYA/aEvWBv2Af2hf1gfzgADoSD4GA4BA6Dw+EIOBKOgqPhGDgWjoPj4QRY/IoWToKT4RQ4FU6D0+EMOBN6Qx3UQx84C86GvtAP" +
            "+sMAGAiDoAEaYTAMgaEwDIbDCBgJo6AJxsCT8Svid8Vvjz8c/zD+Xfy9+Afx7+MbJrRKaJQwIKFPwrSEoASn/zx/0R/6L/Pf6d/N" +
            "ylDvsCf+7/y7533wH1dQbsH2wsuFVwufFr4rfFL4svBZ4efCF4VluNJcJa4tV4OrwtXlWnB9uL5cF64bN5qbwc3kpnNR3GwuhPPn" +
            "dkUkc3O4bC6Xm8st4KYbZhl8DLMNgwLW6KYH+AYkFg+FRwTsdXQ0dDB0MSRnDzYMwnEBWb5zfT2+q3xX+y7xNcNYGAfjYQJMhEnQ" +
            "ApOhFabAVGiDaTAd2mEGnAMzoQM6YRbMhnPhPJgDXdANc2EenA8XwHzogQWQgzwEEEIBilCCMlSgChHEkEAKGdTgQrgILoZL4FK4" +
            "DC6HK+BKuAquhmuK9dfCdXA93AA3wk1wM9wCt8JtcDvcAXfCXXA33AP3wn1wPzwAD8JD8DA8Ao/CY/A4/A+egCfhaXgGnoWy7ynf" +
            "Nb7Md6nvJd/Nvht8r/vu9y3jV9bvrm95v8e+N3x/+lb2q+DX06+3Xw2/Vn61/Ib7RfpN9NP7DfYL8bP6vXGu9sN+qX7pfvv9Xvtt" +
            "9rvkd8Vvp98Dv8d+H/2u+T3zu+F3x6+Cfz3/uv49/fv5D/evE9A4wM8/3N/iP8Pf2z/E34pSkQ2lIweag5woC+WgXDQfcQggiCSk" +
            "IIwIokhDC9FitAQtQyuQlrkoc0nmssyVmasyz8Hz8AK8CC/By/AKvAqvwxvwJrwFb8M78C68B+/DB/AhfAQfwyfwKXwGn8MX8CV8" +
            "BV/DN/AtfAffww/wI/wEP8Mv8Cv8Br/DH/AnLIK/4G/4B/6F/6CXUEIoKZQSSgtlhLJCOaG8UEGoKFQSKgtVBC+vqkI1obpQQ6gp" +
            "1BJqC3WEukI9ob7QQGgoNBIaC02EpkIzobnQQmgptBJaC22EtkI7ob3QQegodBI6C12ErsK6zI2Z+zMPZh7KPJx5MvN05pnMC5lX" +
            "Mq9n3s58kPkw80Xm68x3me8zP2Z+yqzi+JZZlPkr829mCUdJRylHOUd5RyVHZUc1Rw1HTUc9RwNHY0cjRzNHC0dLRytHa0cbR1tH" +
            "O0dHRydHZ0cXRzdHd0cPR09HL0cfR3qQw3o7cKhV5AosvGW9ZbFFs5y3HLZctOywbLEctJy0nLA8tdy0ZCgVk19anlvuWXZbPlmq" +
            "JXdM9k9um9wmuX1y9+SuyZ2TuwndhR5CT6GX0FvoI/QV+gn9hQHCQGGQMFgYIgwThgsjhJHCKGG0MEYYK4wTxgsThInCJGGyMEWY" +
            "KkwTpgszhJmCt6AT9IKPMEuYLfgKfkJxkE8IFIIEg2AUgoUQIVQIE8KFCCFSiBJMQrRgFmKFOCG+WD9BSBSSBIuQLFiFFCFVsAlp" +
            "QrpgFzKEOUKm4BCcQpaQLcwV5gm8IAmK8J9wXrgsXBFuCc+EX0JjsbnYKLlh8ojkgORZyfpk3+TU5NjkzGSSXJDsTM5KdicvSGbJ" +
            "K5NXJXPJK5IvJe9OfiW/lt/IkyO9I4Mix0eaIpdFuiOjIy2RSuSKSGvkykgWuS5yQWRqZEbkh8gKUTciK0a9jNwYWTnqZuS2yFuR" +
            "WyLvRnpFHYncGfkosmrUocg/kT2jekUZo4KjpkaFRI2OCouaG9UkSh8VETUiKjJqeNTQqIlRE6I6RG2LKoxKjkqNglExUYeL5yB/" +
            "RzUzNTf9jGon9hKHiKPE8eIkUS/6iUYxTkwWrWKqaBPTxHTRLmaIc8RM0SlmidniXHGemCO6RLeYK+aJ88UFYr7oEQvEQpETeRGI" +
            "UBREUZREWVREVUQiFolIRSZq4kJxkbhYXCIuFZeJy8UV4kpxlbha9PJaI64V14nrxQ3iRnGTuFncIm4Vt4nbxR3iTnGXuFvcI+4V" +
            "94n7xQPiQfGQeFg8Ih4Vj4nHxf/EE+JJ8ZR4Wmxt+hBVyVTCNMv0OKq6KdE0wGQ0jTQFmuaZYkxOk2KymXqbzpjcplzTOVOeKcIU" +
            "akozYdMK0x7TGtM60xXTJtMh0ynTfZNoemDymP6ZukW/NdWLrh8dHv3JNDp6aPTC6OnR/tF9ogui06KHRLePnh2dEc1Hc9GrouXo" +
            "NdH9LDMtWTHZMe6YeTEgBsZ4YlAMjlkUszompjC2MLEwqdBSaC1MKbQVphamFaYXZhRmFmYVZhfOK3QXLig8I54Vz4nnxQviRfGS" +
            "eFm8Il4Vr4nXxRviTfGWeFu8I94V74n3xQfiQ/GR+Fh8Ij4Vn4nPxTfiP7GcVEuqLzWSmkrNpVZSa6mN1FZqJ7WXOkidpM5SF6mb" +
            "1F3qJ/WXBkgDpaHSCGmUNFGaKk2TZkgzJW/JR5oleXnNlnwlPylACpSCJKMUKoVLEVKMFCvFSfFSgpQoWSSblCalS3YpQ5ojZUoO" +
            "ySllSdnSXGme5JbypPmSp7CgsLBQKUSF5woqhdQLaRTSLKRlSIuQNiGtQzqHPM96n/wl+V9yNWsNay1r7/B34e/DP4RXjGgQkRRZ" +
            "KqJOhFdETsL3iCYRvSN6RPSN6BNR1mmI0EWMiJgW4RMRHDErIjViXkR+xIoIGrE/4nbEnYhnES8jenp6efp6BnmGeIZ7xnjGesZ7" +
            "JnjGeaZ49B5fz395p/JO553JO5d3Pu9C3sXi1JWWFJgUkRSflJnkSJqXtCDJk1SYBJLKh/YM3RiaLxVIvAQkKImSJCEJS1RikiYt" +
            "lBZJi6Ul0lJpmbRcWimtklZLa6S10jppvbRB2iRtlrZK26Qd0k5pt7RHOiAdlo5IJ6RT0mnpgnRRuixdka5J16Ub0k3plnRbuiPd" +
            "le5J96WH0iPpsfREeio9k55Lr4v130hvpXfSB+mj9En6In2VfkhF0i/pt/RH+ieVlEvJZeSKciW5slxdriHXlGvLdeR6cn25gdxQ" +
            "biQ3kZvJzeVhYTfCSjtfxXyO+RPzNeZnTBlzOXNZcxVzHXN9cwNzQ3MLcwdza3NHc09zn3B9eEz4lKSZST5J3ZNCXHVnak7ihM69" +
            "zoqR+5ybnGuc65xbnTucz50vnC+dr5y3nYedR503nWed153VI+86Xzs/Or843zqrZFXN+uT87awTWTPLL79vVtOszln1s3pmjc+a" +
            "nOWdlZzlm+WXlZhlzDJlZWTNyYrNisyaMnubX25WdhafdTVuSdbqrDNZbSNPZe3JaiG3lFvJreU2clu5ndxe7iB3kjvLXeVucg+5" +
            "l9xb7iP3lfvJA+VB8mB5iDxMHi6PkEfKo+TR8hh5rDxOHi9PkCfKk+TJ8hR5qjxNni7PkHWyXp4lz5b95AA5UDbIoXKYHCFHylFy" +
            "tBwjm+VYOU6OlxPkRLl4fUG2yqmyTU6T02W7PEfOlB2yU86Ss+W58jzZJbvlXDlPni/nywVyoczJUBZlSZZlVUYylolM5UNZy7Na" +
            "x/SLGRAzKmZsjG/MReWSclm5qtxUbilbYoYbDsd8zuPCZ2gwfG/48fCj4UfCz4SfC78Ufi3cmUASpASasCfhYMKOhDUJmxJeJJxK" +
            "qJ5YK7FuYrfEHomWxIDEqMQxiUmJExNtiemJSuKWxG2JKxMXJj5IvJL4PPFnYpOk9knmhPqJEYm7EoeGDAkZFTI+ZELIoLThaWPT" +
            "JqT5pwWkeaf5pYWkzUozpsWnRaalp+WkzU9DaSvStqRdNFwwMFmTF8mL5aXyMnm5vEJeKa+SV8tr5fXyRnmTvEXeJm+Xd8g75V3y" +
            "bnmPvFfeJ++XD8gH5UPyYfmIfFQ+Jh+X/5NPyCflU/Jp+Yx8Vj4nn5cvyBflS/Jl+Yp8Vb4mX5dvyDflW/Jt+Y58V74n35cfyA/l" +
            "R/LjYv0n8lP5hfxOfi9/kD/Kn+Qv8nf5h/xTLpJ/yb/lP/Jf+Z/spZRQSiqllNJKGaWsUk4pr1RQKiqVlMpKFaWqMtgYaPQzRhpH" +
            "GH2NocY1xrLBVYIDg1cF0+DTwReDy4Y4nQ4nNH8z/479lvoj1ctWwVbPVt9Ww7YmvIutsa2JbYBtoG2QrZltsK2NrbOtla2Dbaot" +
            "1uZjm2Vra5tuG2ebbIu2YRu0IZvbRmyLbEtsm227bMtsV2w3bSdtb2yfbGXSvthqpbVOa5rWOw1rP9kv9pt9TCmdWiX1Z0q51PKp" +
            "DVNbpjZI7ZLaNrVPav/U6akzUseljkr1S41KraZUV2ooNZVaSm2ljlJXqafUVxooDZVGSmOlidJUaaY0V1ooLZVWSmuljdJWaae0" +
            "VzooHZVOSmeli9JV6aZ0V3ooPZVeSm+lj9JX6af0VwYoA5VBymBliDJUGaYMV0YoI5VRymhljDJWGaeMVyYoE5VJymRlilK8PaFM" +
            "U6YrM5SZireiU/SKjzJLma34Kn6KvxKgBCpBikExKsFKceRGCVPClQglUolSTEq0EqOYlVglTglJDU91pHpS56Q6U/NT+VQtdWHq" +
            "xtRtqftSB1qHW6daJ1nHW/2tSdY061zrbEeww+AYPz/KkexIdKQ5shyZjrMpT1N65uYILsEtLBDmC/mCRygUOEEQZEEUkIAFIiwR" +
            "lgprhNXCOmGtsEHYKGwWtgrbhR3CTmGXsFvYK+wTDghHhRPCSeGUcFo4I5wVzgkXhIvCJeGqcE24LtwUbgi3hXvCfeGB8Eh4IjwV" +
            "ngsvhFdCvJKgJCpJikVJVhYoBQpQREVVligrlVXKamWNslZZp6xXNigblU3KZmWLslXZpmxXdig7lV3KbmWPslfZp+xXDigHlUPK" +
            "YeWIclQ5phxX/lNOKCeVU8pp5YxyVjmvXFCuKNeU68pt5Y5yV3mgPFQeKY+VJ8X6T5VnykvllfJaeaO8Vd4p75UPykflk/JZ+aJ8" +
            "Vb4p35Ufyk+lSPml/Fb+KH+Vf4qXWkItqZZSS6tl1LJqOfWl8Fp4J7wXPgtfhK/Cd+Gn8Fv4I/wrnj8rKZYVy4kVxIpiFbGqWE2s" +
            "KdYSa4t1xLpifbGR2ERsKjYTW4odxU5iB7Gz2EPsKfYW+4r9xP7iYHGoOEwcKfYRR4tjxLHiBHGyOFWcJs4UvUWd6CPOEmeLvqK/" +
            "GCQaxEAxWAwRw8RwMUKMFKNEkxgtxohmMV5MFJNEizhQfJ76JvWkdDXtbdrjtNdpZdPHBZZKL5neNL12enm1glpRraRWVquq1dQa" +
            "ak21llpbraPWVeup9dUGakO1kdpYbaI2VZupzdUWaku1ldpabaO2Vdup7dUOake1k9pZ7aJ2U7urPdSeai+1t9pH7av2U/urA9SB" +
            "6iB1sDpEHaoOU4erI9SR6ih1tDpGHauOU8erE9TimwZ1kjpZnaJOVaep09UZ6kzVW/VRZ6mzVV/VT/VXA9TA4tyEQTWqwWqIGqZG" +
            "qBbVpqapdjVTzVbnqnnqgPR+6TPSz7NlakJ6bkpBCkxRU5am3Et+kNzZ2py1ZO1ZB9aRdWKdWU/Wg/Vl/Vk/NoANZEPZCDaSjWZj" +
            "2Tg2nk1gk9hkNpXNYHo2i/kxfxbAglgoi2CRLIqZWDSLYWaWyGKZhQGrYJWsC63Uuta6xLrFutW603rUusm60XrEeth6zXrW+tj6" +
            "wvrM+sT62vrcWirlo/W39Z+1eopXSpmUyin1UiqmtEmpn1InpUFKvlqgIhWrRKUqUzV1obpIXawuUZeqy9UV6ip1tbpGXauuU9er" +
            "G9SN6iZ1s7pF3apuU7erO9Sd6i51t7pH3avuU/erB9SD6iH1sHpEPaoeU4+r/6kn1JPqKfW0ekY9q55Tz6sX1IvqJfWyekW9ql5T" +
            "r6s3ivVvqrfU2+od9a56T72vPlAfqo/Ux+oT9an6TH2uvlBfqq/U1+ob9a36Tn2vflA/qp/Uz+oX9av6Tf2u/lB/qo1SBqe0TGme" +
            "MjylS0r3lGEpfVJGpQxN6ZUyJSUoRZcSkOKTEpMSn3LK8Szdlp6W7kx3peemi+nL0xemr01fmb4ufUt6WK4pNyl3Tq4jNzt3ce7x" +
            "3B25e3NP5j7KPZf7OPdp7sfchnm/c1/k/s39kNsir0FerbxGeRXzeud1yuubNyIvIs+et8D61Lk5ZWvKndSaztrOus7GzubOls42" +
            "zrbOds4OzvbOHs5Kzj7OUc6xzinOmU6TM9E5N8+mOJW5SpH6S/2t/lH/qv9UL1QClUSlUGlUBpVF5VB5VAFVRJVQZVQFVUXVUHVU" +
            "A9VEtVBtVAfVRfVQfdQANUSNUGPUBDVFzVBz1AK1RK1Qa9QGtUXtUHvUAXVEnVBn1AV1Rd1Qd9QD9US9UG/UB/VF/VB/5OU1AA1E" +
            "g9BgNAQNRcPQcDQCjUSj0Gg0Bo1F49B4NAFNRJPQZDQFTUXT0HQ0A81E3kiH9MgHzUKzkS/KU/IVj1KoCApSsMIUTVmkLFaWKcuV" +
            "KS6dy+yKczlc6a4Ml9210uVxLXCtdVHXCtcS12oXdK1ybXcddW1znXNtdO12bXJtcJ10nXdtdb10fXR9cr11fXZdcNVy33N9cd13" +
            "3XBddJVyl3P/cJV3V3RXcVdwt3IPcjd1t3F3dTd0D3WPd/d293B3cPdzD3Nnu1u657gz3Xa30Z3gnuyOcy9we7tD3RnuMLevO9wN" +
            "3RvcK92X3H7IHwWgQBSEDMiIglEICkVhKBxFoEgUhUwoGsWgJDQX5SEPKkACEpGKlqNVaDVag9aidWg92oA2oy1oK9qGdqE9aB/a" +
            "jw6gI+goOo7+QyfQSXQKnUXn0Hl0AV1CV9BVdA1dRzfRLXQb3SnWv4vuoQfoEXqMnqCn6Dl6gV6iV+gNeoc+oI/oE/qMvqCv6Bv6" +
            "jn6gIvQb/UF/0T/khUvgkrg0LoPL4uPuXHeOe51bds91r3E/da91b3NvcZ92X3bvc190H3Sfct92v3I/cL9z182tlfvXXTG3UW6L" +
            "3AG5g3P7OkY6RjvGOKpnF6X/SS9vL2Uvba9jr2jvZK9mH2fvb+9ob2Dvau9hb25vY29t72Ufam9qn233s4+xW+2T7YF2oz3ObreH" +
            "2JPsiXbOvty+wr7TvtZO7SvtOfbVdmJfbF9j32q/aD9kP2O/a79lf2p/Zn9lr5zx1/7bXi2jbkaljHK4Aq6IK+HKuAquiqvjGrgm" +
            "ro3r4Lq4Hq6PG+CGuBFujJvgprg5boFb4ta4DW6L2+H2uAPuiDvhzrgL7oq74x64F+6N++C+uB/ujwfggXgIHoqH4eF4LJ6IJ+HJ" +
            "eCqejmdib6zHPngWno19sR8uXj/AATgQB2EDNuJgHIJDcRgOxxE4EkdhE47GMdiMY3EcjscJOBEnYQtOxlacglOxDafhdGzHzTI6" +
            "ZrTN6J8xImN4xt+sEtkls0tnv8kandsiu2V2q+wu2d2y22d3yu6fPSi7V3bv7KHZo7MnZE/Knpbtl23IjsrOzM3Jzc29kXs/NyiP" +
            "OjTHCscGx0bHZkdGxoRwPoNmkAyWsThjc8bejH0ZhzL+yziTcTbjRMaxjOsZLzLisldGHHCcc1x1PHU8dDxzvHS8c3x2/MhInbN8" +
            "zvo54zJx5k62lVk88zyCh/ds8kR6Yj3j8ifkT+Sn81P5aXwYn4Hn4ExcHHfGWTgbz8XzcA52YTfOxXl4Pl6A87EHF+BCzGEeAwyx" +
            "gEUsYRkrWMUIY0wwxQxreCFehBfjJXgpXoaX4xV4JV6FV+M1eC1eh9fjDXgj3oQ34y14K96Gt+MdeCfehXcX6+/Be/E+vB8fwAfx" +
            "IXwYH8FH8TF8HP+HT+CT+BQ+jc/gs/gcPo8v4Iv4Er6Mr+Cr+Bq+jm/gm/gWvo1D+GA+gTfx8fwcPpNP4pP5ND6fz+E53sPz/GJ+" +
            "Cb+aX8ev5zfw2/it/G5en5/Jdnpee8oU+BaYCrZ5Dnj2enZ7jnquea57bnnuec55zntue4573ni+e354Hnt+en55nngqFPzx1C5o" +
            "UtCsoHNB14JWBd0KBhYMLxhQ0KdgSEGPggkFIwpGFswomFkwsSChIKUgoyC+ILkgp6CwQCjgCkgBK7DlZ+fPz8/JV/KFfBx+Le9e" +
            "3q28O3l38F18D9/HD/BD/Ag/xk/wU/wMP8cv8Ev8Cr/Gb/Bb/A6/xx/wR/wJf8Zf8Ff8DX/HP/BPXIR/4d/4D/6L/2EvUoKUJKVI" +
            "aVKGlCXlSHlSgVQklUhlUoVUJdVIdVKD1CS1SG1Sh9Ql9Uh90oA0JF5ejUhj0oQ0Jc1Ic9KCtCStSGvShrQl7Uh70oF0JJ1IZ9KF" +
            "dCXdSHfSg/QkvUhv0of0Jf1IfzKADCSDyNO813nv84bOb7vAW34pfZbeS2XlEnJ5uZpcVe4od5G7y0NlpzZXy9FcmlvL1fK0+Vq+" +
            "9pdV0qpou6S90j7pnHRJOpD6QCoA68EJMBRGw1OwEA4VYgQHySY5xEXcJJe0Sl9ACghHeAKIQESCCCaMaGQhWUQWkyVkGVlOVpCV" +
            "ZBVZQ9aR9WQj2UQ2ky1kK9lGtpMdZDfZQ/aSfeQoOUaOk//IKXKaDCZDyFAyjAwnI8hIMoqMJmPIWDKOjCcTyEQyiUwmU8hUMo1M" +
            "JzPITOJNdERPfMgsMpv4Ej/iTwJIIAkiBmIkwSSEhJIwEk4iSCQpHjoi0SSGmEksiSPxJIEkkiRiIcnESlJIKrGRNJJerG8nc0gm" +
            "cZK5ZB7JI/NJPikkkEhEJgpRCSWryVqygewi+8kBcpAcIofJCXKSXCSXyC1ymzwgD8kZcpacI+fJBXKZXCFXyXVyg9wkd8hdcp88" +
            "IhlyjszLQBbkDfIaeYm8Wd4qb0Ib0Q40m21Hu9FedAgdRMfQYXQanUEX0Rg8Co/DE/B4PAXPwC+UKmpXVa/q1PvoIXqG3qPX6Bd6" +
            "i36i8rgaroWb4VZ4H9vPBmVmMzfLZQsYYNcgZRq7ze6wu+wBu88esZfsOXvKXrH3rKXWWeumDdD6aUO0odpo7TF5Qp6SZ+Q5eUFe" +
            "klfkNXlD3pJ35D35QD6ST+Qz+UK+km/kO/lBfpIi8ov8Jn/IX/KPeNEStCQtRUvTMrQsLUfL0wq0Iq1EK9MqtCqtRqvTGrQmrUVr" +
            "0zq0Lq1H69MGtCFtRBvTJrQpbUab0xbUy6slbUVb0za0LW1H29MOtCPtRDvTLrQr7Ua70x60J+1Fe9M+tC/tR/vTAXQgHUQH0yF0" +
            "KB1Gh9MRdCT9X147G0VH0zF0LB1Hx9MJdCKdRCfTKXQqnUan0xl0JvWmxVF06kNn0dnUl/pRfxpAA2kQNVAjDaYhNJSG0XAaQSNp" +
            "FDXRaBpDzTSWxtF4mkATaRK10GRqpSk0ldpoGk2ndppB59BM6qBOmlUsl03n0nk0h7qom+bSPDqfLqD51EMLaCHlKE8BhVSgIpWo" +
            "TBWqUkQxJZRSRjW6kC6ii/+n9ZfQpXQZXU5X0JV0FV1N19C1dB1dTzfQjXQT3Uy30K10G91Od9CddBfdTffQvXQf3U8P0IP0ED1M" +
            "j9Cj9Bg9Tv+jJ+hJeoqepmfoWXqOnqcX6EV6iV6mV+hVeo1epzfoTXqL3qZ36F16j96nD+jDYrlH9DF9Qp/SZ/Q5fUFf0lf0NX1D" +
            "39J39D39QD/ST/Qz/UK/0m/0O/1Bf9Ii+ov+pn/oX/qPerESrCT7X9YvxUqzMqwsK8fKswqsIqvEKrMqrCqrxqqzGqwmq8Vqszqs" +
            "LqvH6rMGrCFrxBqzJqwpa83asa6sO+vNBrHBbDibwqazmcyb6ZgP82WBzMCMLJiFsHAWx+JZEktmVpbCUpmNpbF0ZmcZbA5zFstl" +
            "sblsHsthLpbH5rN85mEFrJBxjGcCE5nEZKYwlSGGGWGMLWSL2GK2hC1ly9gKtpKtYqv/p/XXsLVsHVvPNrCNbBPbzLawbWw728F2" +
            "sd1sLzvADrJD7DA7wo6x4+w/doKdYqfZGXaBXWKX2VV2jV1nN9ktdo89ZI/ZE/aMvWCv2Rv2lr1jH9hH9ol9Zl/YV/aNfWc/WBH7" +
            "w/4xL62EVlIrpZXWymheXmW1clp5rYJWUausVdNqaDW12lodra5WX2uoNdIaa020plozrYXWSmuttdHaau209loHraPWSeuiddW6" +
            "az20/2X9nlovrbfWR+ur9dcGaoO1YdpwbYQ2UhuljdHGauO08doEbaI2SZusTdGmatO0mZq3ptP0mo82S5ut+Wp+mr8WoAVqQZpB" +
            "M2rBWogWqoVp4VqEFqlFaSYtWovRzFqsFqfFawlaopakWbRkzaqlaKmarVguTUvX7FqGNkfL1LK0bM2jFWiFGqfxGtCgJmiiJmmy" +
            "pmhEoxrTFmmLtSXaUm2Z1vln2k/x5/OfH3/+L+tXLqpSVLWoWlGNolpFtYvqFzUral7UoqhVUeuidkXtizoUef3/8//w/B+TAhc2" +
            "BLwAAA==";
    }
}
