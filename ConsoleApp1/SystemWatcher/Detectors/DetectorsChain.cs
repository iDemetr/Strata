using System;
using System.Buffers;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

using ConsoleApp1.SystemWatcher.Interfaces;

namespace ConsoleApp1.SystemWatcher.Detectors;

internal sealed class DetectionEngine
{
    readonly List<Detector> _detectors = new();

    public void Register(Detector detector)
        => _detectors.Add(detector);

    public Detector? Classify(DirectoryEvidence evidence, out double confidence)
    {
        confidence = 0;
        Detector? best = null;

        foreach (var detector in _detectors)
        {
            double score = detector.Evaluate(evidence);

            if (score > confidence)
            {
                confidence = score;
                best = detector;
            }
        }

        return best;
    }
}


