using System;
using System.Text;

using ConsoleApp1.SystemWatcher.Detectors;

namespace ConsoleApp1.SystemWatcher.Interfaces;

/// <summary>
/// 
/// </summary>
/// <param name="priopity"></param>
/// <param name="scoreTrashold"></param>
/// <param name="targetRoot"></param>
internal abstract class DetectorBase(int priopity, int scoreTrashold, string targetRoot)
{
    /// <summary>
    /// Приоритет сканера, для продвижения в выдаче
    /// </summary>
    internal int Priority { get; init; } = priopity;

    /// <summary>
    /// Целевой порог очков, для срабатывания детектора
    /// </summary>
    internal int ScoreTrashold { get; init; } = scoreTrashold;

    /// <summary>
    /// Рабочая директория. Должна быть абсолютным именем.
    /// </summary>
    internal string TargetRoot { get; init; } = targetRoot;

    /// <summary>
    /// Набор правил, по которым может работать детектор программ
    /// </summary>
    internal List<DetectionPattern> Patterns { get; init; }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    internal abstract bool Can_Handle(string path);

    /// <summary>
    /// True - если по текущему пути отработал детектор по паттерну
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    internal abstract bool IsDetected(string path, out int score);
}
