using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using BetterFusion.Core;
using UnityEngine;

namespace BetterFusion.Security;

public static class NetworkSecurityValidator
{
    private static readonly Regex UnsafeTmpTagsRegex = new(
        @"</?(size|voffset|sprite|material|font|line-height|line-indent|margin|mark|mspace|noparse|page|pos|space|style|width|cspace|indent)\b[^>]*>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

    public static bool IsValidPosition(Vector3 v, float maxAbsCoord = 50000f)
    {
        return IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z) &&
               Mathf.Abs(v.x) <= maxAbsCoord &&
               Mathf.Abs(v.y) <= maxAbsCoord &&
               Mathf.Abs(v.z) <= maxAbsCoord;
    }

    public static bool IsValidQuaternion(Quaternion q)
    {
        if (!IsFinite(q.x) || !IsFinite(q.y) || !IsFinite(q.z) || !IsFinite(q.w))
        {
            return false;
        }

        float sqrMag = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
        return sqrMag > 0.0001f && sqrMag < 10f;
    }

    public static string SanitizeDisplayText(string? input, int maxLength = 64)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        string cleaned = input;

        if (BetterFusionConfig.Instance.SanitizeRichText)
        {
            cleaned = UnsafeTmpTagsRegex.Replace(cleaned, string.Empty);
        }

        var sb = new StringBuilder(Math.Min(cleaned.Length, maxLength));
        int consecutiveNonSpacing = 0;

        for (int i = 0; i < cleaned.Length && sb.Length < maxLength; i++)
        {
            char c = cleaned[i];
            if (c < ' ' && c != '\n' && c != '\r' && c != '\t')
            {
                continue;
            }

            if (c == '\r' || c == '\n')
            {
                c = ' ';
            }

            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category == UnicodeCategory.NonSpacingMark || category == UnicodeCategory.EnclosingMark)
            {
                consecutiveNonSpacing++;
                if (consecutiveNonSpacing > 2)
                {
                    continue;
                }
            }
            else
            {
                consecutiveNonSpacing = 0;
            }

            sb.Append(c);
        }

        return sb.ToString().Trim();
    }

    public static string SanitizeMetadataValue(string? key, string? value)
    {
        int maxLen = BetterFusionConfig.Instance.MaxMetadataValueLength;
        if (!string.IsNullOrEmpty(key) && key.Contains("Description", StringComparison.OrdinalIgnoreCase))
        {
            maxLen = Math.Max(maxLen, 180);
        }

        return SanitizeDisplayText(value, maxLen);
    }

    public static bool IsValidBarcode(string? barcode)
    {
        if (string.IsNullOrWhiteSpace(barcode) || barcode.Length > 192)
        {
            return false;
        }

        for (int i = 0; i < barcode.Length; i++)
        {
            if (char.IsControl(barcode[i]))
            {
                return false;
            }
        }

        return true;
    }
}
