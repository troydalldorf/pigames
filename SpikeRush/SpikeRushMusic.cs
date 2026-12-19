using Core.Sounds;

namespace SpikeRush;

/// <summary>Spike Rush's music: a driving F minor run, faster in each zone. The floor and ceiling flash on its beat.</summary>
public static class SpikeRushMusic
{
    public static readonly Song Rush = new("spike rush", new Arrangement(
        Chords: "Fm Fm Db Eb  Fm Fm Db C  Bbm Fm Db Ab  Bbm Db C C",
        Lead: """
            F5:.5 Ab5:.5 C6:.5 Ab5:.5 F6 C6 | Ab5:.5 F5:.5 C6:.5 Ab5:.5 F5:2 | F5:.5 Ab5:.5 Db6:.5 Ab5:.5 F6 Db6 | Eb6:.5 Bb5:.5 G5:.5 Bb5:.5 Eb6:2 |
            F6:1.5 Eb6:.5 C6 Ab5 | C6:1.5 Ab5:.5 F5:2 | Db6 Ab5 F5 Ab5 | G5 C6 E6:2 |
            Db6:.5 Bb5:.5 F5:.5 Bb5:.5 Db6 F6 | C6:.5 Ab5:.5 F5:.5 Ab5:.5 C6:2 | Db6:.5 Ab5:.5 F5:.5 Ab5:.5 Db6 F6 | Eb6 C6 Ab5:2 |
            F6 Db6 Bb5 Db6 | F6 Ab5 Db6 F6 | E6 G6 E6 C6 | C6:3 -
            """,
        Bass: "rorororo", Comp: "0120120120120121",
        Drums: "B.o.B.o.B.o.B.o.", FullDrums: "B.ohX.ohB.ohX.oh"), new double[] { 128, 137, 146, 156 });
}
