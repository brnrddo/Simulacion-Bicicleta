// ============================================================
// RepetitionResumeTests.cs
// Retomar a un participante desde sus registros: repeticiones terminadas
// (con trial_end), a medias, de otro participante o condicion.
// ============================================================

using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

public class RepetitionResumeTests
{
    [Test]
    public void Next_IsMaxFinishedPlusOne_IncompleteIsRepeated()
    {
        Assert.That(RepetitionResume.Next(new List<(int, bool)>()), Is.EqualTo(1));
        Assert.That(RepetitionResume.Next(new List<(int, bool)> { (1, true), (2, true) }), Is.EqualTo(3));
        Assert.That(RepetitionResume.Next(new List<(int, bool)> { (1, true), (2, true), (3, false) }), Is.EqualTo(3), "la 3 quedo a medias: se repite");
        Assert.That(RepetitionResume.Next(new List<(int, bool)> { (1, false) }), Is.EqualTo(1));
    }

    [Test]
    public void RepetitionOf_OnlyThatParticipantAndCondition()
    {
        Assert.That(RepetitionResume.RepetitionOf("P07_base_rep03_20261203_150023_meta.txt", "P07", "base"), Is.EqualTo(3));
        Assert.That(RepetitionResume.RepetitionOf("P070_base_rep03_20261203_150023_meta.txt", "P07", "base"), Is.Null);
        Assert.That(RepetitionResume.RepetitionOf("P07_otra_rep03_20261203_150023_meta.txt", "P07", "base"), Is.Null);
        Assert.That(RepetitionResume.RepetitionOf("P07_base_rep03_20261203_150023_events.csv", "P07", "base"), Is.Null);
    }

    [Test]
    public void Scan_ReadsTrialEndFromMetaFiles()
    {
        string dir = Path.Combine(Path.GetTempPath(), "simbici_resume_" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "P07_base_rep01_20261203_100000_meta.txt"), "participant=P07\ntrial_end=reason=meta;completed=1\n");
            File.WriteAllText(Path.Combine(dir, "P07_base_rep02_20261203_101000_meta.txt"), "participant=P07\ntrial_end=reason=manual;completed=0\n");
            File.WriteAllText(Path.Combine(dir, "P07_base_rep03_20261203_102000_meta.txt"), "participant=P07\n");   // se cerro a medias
            File.WriteAllText(Path.Combine(dir, "P08_base_rep05_20261203_102000_meta.txt"), "trial_end=x\n");
            var s = RepetitionResume.Scan(dir, "P07", "base");
            Assert.That(s, Has.Count.EqualTo(3));
            Assert.That(RepetitionResume.Next(s), Is.EqualTo(3));
            Assert.That(RepetitionResume.Next(RepetitionResume.Scan(dir, "P09", "base")), Is.EqualTo(1));
            Assert.That(RepetitionResume.Scan(Path.Combine(dir, "no_existe"), "P07", "base"), Is.Empty);
        }
        finally { Directory.Delete(dir, true); }
    }
}
