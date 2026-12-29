
namespace CORE.Helpers;

public static class Levenshtein
{
    /// <summary>
    /// Классический Levenshtein с early exit при превышении порога.
    /// </summary>
    public static int GetLevenshtein(this string a, string b, int threshold)
    {
        return Calc(a, b, threshold);
    }

    /// <summary>
    /// Классический Levenshtein с early exit при превышении порога.
    /// </summary>
    public static int Calc(string a, string b, int threshold)
    {
        if (a == b) return 0;
        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;

        // Обрезаем если разница длин уже превышает порог
        if (Math.Abs(a.Length - b.Length) > threshold)
            return threshold + 1;

        var prev = new int[b.Length + 1];
        var curr = new int[b.Length + 1];

        for (int j = 0; j <= b.Length; j++)
            prev[j] = j;

        for (int i = 1; i <= a.Length; i++)
        {
            curr[0] = i;
            int rowMin = curr[0];

            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(
                    Math.Min(curr[j - 1] + 1, prev[j] + 1),
                    prev[j - 1] + cost);
                rowMin = Math.Min(rowMin, curr[j]);
            }

            // Early exit: вся строка уже дороже порога
            if (rowMin > threshold)
                return threshold + 1;

            (prev, curr) = (curr, prev);
        }

        return prev[b.Length];
    }
}