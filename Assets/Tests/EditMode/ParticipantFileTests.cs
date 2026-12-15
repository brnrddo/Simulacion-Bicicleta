// ============================================================
// ParticipantFileTests.cs
// Archivo CSV del participante (F3b): separadores, coma decimal, columnas
// faltantes o desconocidas, errores, matriz y semilla por repeticion.
// ============================================================

using System.Collections.Generic;
using NUnit.Framework;

public class ParticipantFileTests
{
    private const string Full = "participante,repeticiones,C2_C3,C2_C1,C4_C1,C4_C3,de_matriz_pct,estacionados,ciclistas_por_100m,peatones_por_100m\n" +
                                "P07,6,500,10,500,10,10,50,2,8\n";

    [Test]
    public void Comma_ReadsAllColumns()
    {
        var w = new List<string>();
        var p = ParticipantFile.Parse(Full, out string error, w);
        Assert.That(error, Is.Null);
        Assert.That(w, Is.Empty);
        Assert.That(p.participante, Is.EqualTo("P07"));
        Assert.That(p.repeticiones, Is.EqualTo(6));
        Assert.That(p.od, Has.Count.EqualTo(4));
        Assert.That(p.od[0], Is.EqualTo(("C2", "C3", 500f)));
        Assert.That(p.estacionadosPct, Is.EqualTo(50f));
        Assert.That(p.ciclistasPor100m, Is.EqualTo(2f));
        Assert.That(p.peatonesPor100m, Is.EqualTo(8f));
    }

    [Test]
    public void Semicolon_DecimalComma_Bom_AndCrLf()
    {
        string text = "﻿Participante;Repeticiones;C2_C3;de_matriz_pct;Estacionados;ciclistas_por_100m;peatones_por_100m\r\n" +
                      "P08;3;450,5;12,5;25;1,5;6\r\n";
        var p = ParticipantFile.Parse(text, out string error, new List<string>());
        Assert.That(error, Is.Null);
        Assert.That(p.participante, Is.EqualTo("P08"));
        Assert.That(p.od[0].mean, Is.EqualTo(450.5f).Within(1e-4f));
        Assert.That(p.deMatrizPct, Is.EqualTo(12.5f).Within(1e-4f));
        Assert.That(p.ciclistasPor100m, Is.EqualTo(1.5f).Within(1e-4f));
    }

    [Test]
    public void Matrix_UsesSdPercentOfEachMean()
    {
        var p = ParticipantFile.Parse(Full, out _, null);
        var m = p.ToMatrix();
        Assert.That(m.pairs, Has.Count.EqualTo(4));
        Assert.That(m.pairs[0].sdVehPerHour, Is.EqualTo(50f).Within(1e-4f));
        Assert.That(m.pairs[1].sdVehPerHour, Is.EqualTo(1f).Within(1e-4f));
    }

    [Test]
    public void MissingAndUnknownColumns_Warn_EmptyCellUsesMenu()
    {
        var w = new List<string>();
        var p = ParticipantFile.Parse("participante,estacionados,color\nP09,,rojo\n", out string error, w);
        Assert.That(error, Is.Null);
        Assert.That(p.estacionadosPct, Is.Null, "celda vacia = valor del menu");
        Assert.That(p.ToMatrix(), Is.Null);
        Assert.That(w.Exists(x => x.Contains("desconocida")), Is.True);
        Assert.That(w.Exists(x => x.Contains("repeticiones")), Is.True);
        Assert.That(w.Exists(x => x.Contains("matriz")), Is.True);
    }

    [Test]
    public void Errors_NoParticipant_BadNumber_BadRepetitions_WrongColumnCount()
    {
        Assert.That(ParticipantFile.Parse("repeticiones\n3\n", out string e1, null), Is.Null);
        Assert.That(e1, Does.Contain("participante"));
        Assert.That(ParticipantFile.Parse("participante,C2_C3\nP1,quinientos\n", out string e2, null), Is.Null);
        Assert.That(e2, Does.Contain("numero"));
        Assert.That(ParticipantFile.Parse("participante,repeticiones\nP1,2.5\n", out string e3, null), Is.Null);
        Assert.That(e3, Does.Contain("entero"));
        Assert.That(ParticipantFile.Parse("participante,repeticiones\nP1\n", out string e4, null), Is.Null);
        Assert.That(e4, Does.Contain("columnas"));
        Assert.That(ParticipantFile.Parse("participante\n", out string e5, null), Is.Null);
        Assert.That(e5, Does.Contain("filas"));
    }

    [Test]
    public void ParkedLevel_IsClampedTo0_100()
    {
        var w = new List<string>();
        var p = ParticipantFile.Parse("participante,estacionados\nP1,130\n", out _, w);
        Assert.That(p.estacionadosPct, Is.EqualTo(100f));
        Assert.That(w.Exists(x => x.Contains("fuera de 0-100")), Is.True);
    }

    [Test]
    public void Seed_IsStable_AndChangesWithRepetitionAndParticipant()
    {
        int a = ParticipantFile.DeriveSeed("P07", 1);
        Assert.That(ParticipantFile.DeriveSeed("P07", 1), Is.EqualTo(a));
        Assert.That(ParticipantFile.DeriveSeed(" P07 ", 1), Is.EqualTo(a), "espacios no cambian la semilla");
        Assert.That(ParticipantFile.DeriveSeed("P07", 2), Is.Not.EqualTo(a));
        Assert.That(ParticipantFile.DeriveSeed("P08", 1), Is.Not.EqualTo(a));
        Assert.That(a, Is.GreaterThanOrEqualTo(0));
        // Valor fijo: si cambia, las semillas de sesiones ya hechas dejan de reproducirse
        Assert.That(a, Is.EqualTo(411945842));
    }
}
