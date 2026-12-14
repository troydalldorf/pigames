namespace GearWorks;

/// <summary>The campaign: four halls of workshops. Every bench was grown by the offline designer
/// (tests/GearWorksSim/Designer.cs, briefs in Drafts.cs) from an intended train, then given decoy
/// pegs, bells, stray idlers and bolts while the solver kept the minimal solution unique. The
/// simulator re-proves every line: par is the minimum, the stored solutions are all the minimal
/// ones. Specs: motor/out/bell/idler x,y size (rX = rear deck), out target ratio, style and label
/// offset; bolt x,y r; bar x,y w h; inv tray; holes pegs; sol peg=part (front then rear).</summary>
public static class Workshop
{
    public static IReadOnlyList<GearLevel> Levels { get; } = Array.AsReadOnly(new[]
    {
        // FIRST MESH: 6 pegs, par 1, 1 min solutions, 14 all (1 irreducible), 20 states
        new GearLevel("FIRST MESH", "FIT ONE GEAR", 0, "motor 48,27 M; out 48,43 M 1/1 Flywheel -1,8; inv S1 M1 L2; holes 48,19 38,27 40,33 46,35 54,35 38,43; sol 54,35=L"),
        // REVERSE: 9 pegs, par 2, 1 min solutions, 6 all (1 irreducible), 29 states
        new GearLevel("REVERSE", "EACH MESH TURNS BACK", 0, "motor 17,24 L; out 47,18 L -1/1 Piston -1,10; inv S1 M2 L1; holes 17,14 37,18 29,20 7,24 29,24 37,26 11,32 35,32 17,34; sol 37,18=M 29,24=L"),
        // SMALL IS FAST: 11 pegs, par 2, 1 min solutions, 8 all (1 irreducible), 58 states
        new GearLevel("SMALL IS FAST", "SPEED IS SIZE", 0, "motor 46,33 L; out 54,13 S -3/1 Flywheel -9,-2; inv M3 L1; holes 42,19 54,19 48,21 54,23 40,25 54,27 36,33 56,33 38,39 54,39 46,45; sol 54,19=M 54,27=M"),
        // CORNER MESH: 12 pegs, par 2, 1 min solutions, 5 all (1 irreducible), 32 states
        new GearLevel("CORNER MESH", "M AND L MESH 6 BY 8", 0, "motor 19,38 M; out 27,14 M -1/1 Dynamo 8,-2; inv S1 M2 L1; holes 13,20 19,20 25,22 33,22 7,30 19,30 25,30 11,32 7,38 11,38 31,38 19,48; sol 19,20=L 19,30=M"),
        // BOLTED DOWN: 14 pegs, par 3, 1 min solutions, 8 all (1 irreducible), 80 states
        new GearLevel("BOLTED DOWN", "BIG GEARS HIT BOLTS", 0, "motor 19,29 M; out 41,43 M 1/1 Flywheel 8,-2; bolt 47,51 1; bolt 24,49 1; bolt 32,48 2; inv S1 M2 L2; holes 19,17 11,23 7,29 11,29 29,29 33,29 19,37 25,37 33,37 45,37 25,41 11,43 19,45 25,45; sol 19,37=M 25,37=S 33,37=L"),
        // SHORT STOCK: 17 pegs, par 4, 1 min solutions, 1 all (1 irreducible), 72 states
        new GearLevel("SHORT STOCK", "EVERY PART COUNTS", 0, "motor 46,44 L; out 14,42 M -3/2 Dynamo -5,-12; inv S1 M2 L1; holes 38,32 22,36 30,36 52,36 38,38 30,40 4,42 22,44 30,44 38,44 56,44 30,48 8,50 14,50 22,50 26,50 38,50; sol 30,44=L 38,44=S 14,50=M 22,50=M"),
        // SHARE THE DRIVE: 18 pegs, par 3, 1 min solutions, 8 all (1 irreducible), 180 states
        new GearLevel("SHARE THE DRIVE", "ONE GEAR, TWO JOBS", 0, "motor 36,36 M; out 16,26 S -2/1 Flywheel -1,-10; out 54,42 M 1/1 Piston -1,8; inv S1 M1 L3; holes 36,14 24,16 36,18 44,20 24,26 36,26 30,28 44,30 16,34 22,34 54,34 26,36 44,36 16,38 28,42 44,42 36,46 46,48; sol 24,26=L 36,26=L 44,42=L"),
        // QUIET BELL: 17 pegs, par 3, 1 min solutions, 6 all (1 irreducible), 66 states
        new GearLevel("QUIET BELL", "BELLS STAY STILL", 1, "motor 19,29 M; out 9,49 S 2/1 Dynamo 6,-2; bell 37,35 M; inv S2 M1 L2; holes 11,23 27,23 37,25 43,27 9,29 29,29 7,35 19,35 27,35 49,35 9,41 19,41 25,41 29,41 33,41 29,45 29,51; sol 19,35=S 9,41=L 19,41=M"),
        // STRAY IDLERS: 19 pegs, par 4, 1 min solutions, 8 all (1 irreducible), 151 states
        new GearLevel("STRAY IDLERS", "ODD LOOPS LOCK", 1, "motor 46,22 M; out 28,48 M -1/1 Flywheel -11,-2; idler 22,36 L; idler 40,14 S; inv S2 M2 L2; holes 32,14 46,14 32,20 38,22 54,22 22,26 40,26 46,28 52,28 34,32 34,36 46,36 54,36 38,42 54,42 46,44 36,48 46,48 46,52; sol 46,28=S 46,36=L 36,48=M 46,48=L"),
        // TWIN MOTORS: 21 pegs, par 4, 1 min solutions, 22 all (1 irreducible), 546 states
        new GearLevel("TWIN MOTORS", "THE CCW MOTOR", 1, "motor 54,47 M; motor 28,33 L -1/1; out 26,47 M 1/1 Dynamo -11,-2; out 28,17 L -1/1 Piston 10,-2; inv S1 M4 L1; holes 20,11 18,17 20,23 34,25 40,25 44,25 20,27 42,31 16,33 40,35 54,37 20,39 48,39 34,41 38,41 34,47 40,47 46,47 34,51 40,51 46,51; sol 34,25=M 34,47=M 40,47=S 46,47=M"),
        // CROSSWIND: 22 pegs, par 5, 1 min solutions, 2 all (1 irreducible), 367 states
        new GearLevel("CROSSWIND", "SAME SPEED, OTHER WAY", 1, "motor 43,39 M; out 9,47 S -2/1 Dynamo -1,-10; out 59,45 S 2/1 Flywheel -1,-10; bell 43,23 M; inv S2 M3 L2; holes 43,13 51,29 31,31 37,31 43,31 51,33 29,35 17,39 35,39 51,39 23,41 29,41 51,45 15,47 23,47 29,47 37,47 43,47 51,49 23,51 29,51 37,51; sol 51,45=L 15,47=M 23,47=M 29,47=S 37,47=L"),
        // BELL TOWER: 24 pegs, par 5, 1 min solutions, 6 all (1 irreducible), 237 states
        new GearLevel("BELL TOWER", "TWO BELLS", 1, "motor 45,24 L; out 19,22 L 1/1 Piston -1,-14; bell 43,50 S; bell 33,16 S; bolt 52,28 1; bolt 9,24 1; inv M4 L3; holes 27,16 39,16 51,16 33,24 9,30 13,30 29,30 37,30 37,34 9,36 13,36 21,36 45,36 49,36 55,36 19,42 29,42 37,42 43,42 15,44 37,46 29,50 37,50 53,50; sol 13,30=M 21,36=L 45,36=L 29,42=M 37,42=M"),
        // IDLER YARD: 24 pegs, par 5, 1 min solutions, 5 all (1 irreducible), 223 states
        new GearLevel("IDLER YARD", "USE WHAT IS BOLTED", 1, "motor 46,29 L; out 14,17 L 1/1 Dynamo -13,-2; idler 14,31 M; idler 32,29 M; idler 38,47 M; inv S2 M3 L2; holes 22,11 24,15 28,15 38,15 46,15 54,15 32,21 40,21 46,21 52,21 56,21 22,23 22,27 38,29 22,31 22,37 26,37 8,39 22,41 42,41 46,41 46,45 30,47 46,51; sol 28,15=L 38,15=M 46,15=M 46,21=S 22,23=M"),
        // CLOCK SPRING: 25 pegs, par 5, 1 min solutions, 8 all (1 irreducible), 572 states
        new GearLevel("CLOCK SPRING", "THREE MACHINES", 1, "motor 43,35 L; out 27,35 L 1/1 Dynamo -1,10; out 43,15 L 1/1 Flywheel 10,-2; out 57,49 S 3/1 Flywheel -9,-2; bell 51,27 S; inv S3 M4; holes 33,15 35,21 51,21 57,21 27,25 31,25 35,25 39,25 43,25 57,27 19,29 35,29 57,31 15,35 35,35 51,35 57,35 57,39 51,41 21,43 33,43 37,43 57,43 35,47 43,47; sol 43,25=M 35,35=S 51,35=S 57,35=M 57,43=M"),
        // ESCAPEMENT: 28 pegs, par 6, 1 min solutions, 5 all (1 irreducible), 472 states
        new GearLevel("ESCAPEMENT", "THE CLOCKROOM TEST", 1, "motor 46,36 L; motor 16,40 M -1/1; out 38,48 S 3/1 Flywheel 6,-2; out 54,12 S 3/1 Dynamo 6,-2; out 28,32 M 1/1 Flywheel -1,-12; bell 38,22 M; bell 8,48 M; idler 16,24 M; inv S2 M5 L1; holes 44,12 48,12 32,14 22,16 44,18 50,18 54,18 50,22 4,24 8,24 46,24 54,24 24,26 38,30 54,30 4,32 12,32 16,32 8,34 20,34 36,34 6,40 22,40 28,40 38,42 22,44 16,48 32,50; sol 54,18=M 54,24=S 54,30=M 22,40=S 28,40=M 38,42=M"),
        // TWO DECKS: 11 pegs, par 2, 1 min solutions, 6 all (1 irreducible), 85 states
        new GearLevel("TWO DECKS", "COMPOUND SHAFTS", 2, "motor 14,31 L; out 12,45 rM -3/4 Flywheel 8,-2; inv M2 SM1; holes 14,21 6,25 22,25 4,31 24,31 6,37 20,39 6,41 6,45 6,49 20,51; sol 6,37=M 6,45=MS"),
        // FLIP SIDE: 15 pegs, par 3, 1 min solutions, 2 all (1 irreducible), 81 states
        new GearLevel("FLIP SIDE", "FLIP THE COMPOUND", 2, "motor 16,42 M; out 16,18 rL 4/3 Piston 10,-2; bolt 7,16 2; bolt 20,34 1; inv S1 M1 L1 SM1; holes 4,24 8,24 24,24 4,32 8,32 12,32 16,32 8,36 8,42 24,42 28,42 8,46 10,50 16,50 22,50; sol 8,24=SM 8,32=L 8,42=M"),
        // BACK TO FRONT: 16 pegs, par 3, 1 min solutions, 4 all (1 irreducible), 285 states
        new GearLevel("BACK TO FRONT", "TWO SHAFTS, TWO DECKS", 2, "motor 47,23 M; out 13,15 M 2/1 Dynamo -1,8; inv M1 L1 SL1 ML1; holes 21,11 21,15 25,15 33,15 41,15 49,15 53,15 29,21 35,23 39,23 55,23 59,23 21,25 55,29 47,31 47,35; sol 21,15=ML 33,15=SL 41,15=L"),
        // STEP RATIOS: 20 pegs, par 4, 1 min solutions, 8 all (1 irreducible), 437 states
        new GearLevel("STEP RATIOS", "RATIOS MULTIPLY", 2, "motor 17,34 M; out 35,28 M -3/4 Flywheel 8,-2; bell 33,14 M; inv S2 M1 L1 SM1 ML1; holes 13,14 17,14 25,14 45,14 17,20 13,22 25,22 31,22 35,22 45,22 11,26 19,26 25,28 5,34 25,34 41,36 25,38 33,40 17,44 25,44; sol 25,22=ML 35,22=SM 25,28=S 25,34=M"),
        // GEAR TRAIN: 23 pegs, par 5, 1 min solutions, 6 all (1 irreducible), 1655 states
        new GearLevel("GEAR TRAIN", "A TWO STAGE TRAIN", 2, "motor 11,26 M; out 37,52 S 4/9 Piston 6,-2; bell 11,12 S; inv S1 M2 L2 SL1 ML1; holes 21,12 25,16 11,18 15,18 19,18 33,20 17,26 25,26 35,26 17,30 23,34 31,34 37,36 11,38 19,38 25,38 29,38 39,40 19,46 23,46 31,46 37,46 25,52; sol 17,26=S 25,26=L 25,38=LM 31,46=SL 37,46=M"),
        // TWO RATIOS: 24 pegs, par 5, 1 min solutions, 15 all (1 irreducible), 5184 states
        new GearLevel("TWO RATIOS", "FAST AND SLOW", 2, "motor 20,42 L; out 42,50 S -2/1 Flywheel -9,-2; out 54,50 S 2/1 Piston 6,-2; inv S1 M2 L2 SM1 SL1; holes 20,22 14,26 36,28 20,30 30,30 42,30 20,34 30,34 36,34 42,34 46,34 12,36 30,38 42,38 54,38 30,42 36,42 42,42 46,42 50,42 54,42 12,48 28,48 48,50; sol 20,34=SM 30,34=SL 36,34=M 42,42=L 54,42=L"),
        // DECK SWITCH: 27 pegs, par 6, 1 min solutions, 2 all (1 irreducible), 8592 states
        new GearLevel("DECK SWITCH", "IDLERS ON TWO DECKS", 2, "motor 49,20 S; out 7,28 M -1/2 Piston -5,8; idler 49,40 L; idler 23,22 S; inv S1 M3 L2 SM2; holes 7,12 11,14 21,14 29,14 35,14 43,14 49,14 57,14 15,16 13,20 37,20 17,22 29,22 33,22 41,22 31,28 37,28 45,28 49,28 59,28 23,30 43,32 23,34 29,34 57,34 43,48 55,48; sol 21,14=M 29,14=M 35,14=SM 43,14=SM 49,14=M 13,20=L"),
        // GEARBOX: 30 pegs, par 7, 1 min solutions, 4 all (1 irreducible), 17105 states
        new GearLevel("GEARBOX", "THE GEARBOX TEST", 2, "motor 42,38 M; out 36,50 rM -1/2 Flywheel -19,-2; out 26,30 rS -3/1 Flywheel -1,-10; out 54,12 rS 6/1 Dynamo 6,-2; bell 12,30 L; inv S2 M3 L1 SM1 SL1 ML1; holes 44,12 42,18 12,20 48,20 54,20 34,24 42,24 48,26 56,26 38,28 42,28 52,28 32,30 34,34 18,38 26,38 34,38 50,38 54,38 18,42 30,42 34,42 10,44 26,44 42,44 52,44 48,46 42,50 54,50 48,52; sol 48,20=M 54,20=SL 42,28=L 26,38=ML 34,38=M 42,44=S 42,50=MS"),
        // FURNACE: 30 pegs, par 6, 1 min solutions, 4 all (1 irreducible), 8091 states
        new GearLevel("FURNACE", "HEAT AND HUSH", 3, "motor 26,34 M; out 26,12 S 2/1 Flywheel 6,-2; out 50,28 M 2/3 Dynamo -5,-12; bell 50,48 M; bell 26,50 M; inv S1 M2 L3 SM1 SL1; holes 38,12 18,14 10,18 26,18 18,20 34,20 42,22 6,24 14,24 18,24 26,26 10,28 34,28 42,28 10,34 18,34 34,34 42,34 50,34 56,36 34,38 40,40 50,40 12,42 26,42 30,42 36,42 58,42 40,48 16,50; sol 26,18=M 18,24=L 34,28=L 42,28=SM 18,34=M 50,34=SL"),
        // BELLWORKS: 34 pegs, par 7, 1 min solutions, 3 all (1 irreducible), 11469 states
        new GearLevel("BELLWORKS", "THREE BELLS", 3, "motor 30,31 M; out 52,21 M 1/1 Piston 8,-2; out 24,45 S 4/3 Piston -5,6; bell 12,45 S; bell 46,31 M; bell 36,49 M; inv S1 M3 L3 SM1 SL1; holes 18,11 46,11 52,11 24,13 40,13 18,15 32,15 46,17 8,21 18,21 30,21 40,21 46,21 36,23 36,27 8,29 18,29 38,31 54,31 58,31 18,33 10,35 4,39 12,39 18,39 24,39 30,39 36,39 52,39 30,43 4,45 18,47 44,49 4,51; sol 18,21=L 30,21=L 40,21=M 46,21=S 18,29=SM 18,39=SL 24,39=M"),
        // CROSSHEAD: 34 pegs, par 8, 1 min solutions, 10 all (1 irreducible), 21949 states
        new GearLevel("CROSSHEAD", "STRAY IRON", 3, "motor 32,38 L; out 6,24 rM 3/1 Piston -1,-12; out 46,24 L 1/1 Dynamo 10,-2; out 52,46 rM -3/1 Flywheel 8,-2; idler 20,24 M; idler 6,46 M; bolt 8,39 2; bolt 29,17 2; bolt 25,46 1; inv S3 M3 L2 SM2; holes 20,12 32,12 46,12 38,14 14,18 24,18 54,18 32,24 38,24 20,30 32,30 54,30 58,30 6,32 12,32 16,32 24,32 40,32 20,34 46,34 52,34 14,38 20,38 44,38 52,38 58,38 40,44 44,44 14,46 18,46 32,48 14,50 44,50 22,52; sol 32,24=M 38,24=S 32,30=S 6,32=SM 12,32=M 20,38=L 44,38=L 52,38=SM"),
        // TWIN DRIVE: 32 pegs, par 7, 1 min solutions, 6 all (1 irreducible), 54706 states
        new GearLevel("TWIN DRIVE", "TWO MOTORS, THREE JOBS", 3, "motor 19,45 M; motor 47,31 M -1/1; out 7,39 rM -1/2 Piston -5,-12; out 31,15 rM -3/2 Flywheel -19,-2; out 55,37 S -2/1 Flywheel -1,6; inv S1 M4 L2 SM1 ML1; holes 47,19 27,23 37,23 41,23 47,23 55,23 31,25 37,27 29,29 37,31 55,31 15,33 27,33 19,35 37,35 15,39 27,39 33,39 37,39 41,39 49,39 47,43 7,45 13,45 27,45 37,45 31,47 27,49 7,51 11,51 15,51 37,51; sol 37,23=ML 37,31=M 55,31=M 27,39=L 37,39=M 7,45=MS 13,45=S"),
        // ROLLING MILL: 32 pegs, par 8, 1 min solutions, 20 all (1 irreducible), 76073 states
        new GearLevel("ROLLING MILL", "FOUR SHAFTS", 3, "motor 38,29 M; out 52,27 M -4/3 Piston -5,-12; out 12,39 L -4/1 Piston -1,10; inv S1 M3 L2 SM2 SL1 ML1; holes 18,13 24,13 12,19 24,19 18,21 38,21 4,23 12,23 32,23 46,23 24,25 4,29 12,29 24,29 32,29 4,33 24,35 32,35 52,35 58,35 38,37 44,37 48,37 32,39 24,41 30,43 58,43 20,45 36,45 40,45 44,45 52,45; sol 18,21=L 12,29=M 24,29=MS 32,29=SL 52,35=ML 38,37=M 44,45=L 52,45=SM"),
        // STEAM HAMMER: 36 pegs, par 9, 1 min solutions, 3 all (1 irreducible), 71876 states
        new GearLevel("STEAM HAMMER", "DEEP REDUCTION", 3, "motor 38,44 M; out 14,16 S 4/1 Flywheel 6,-2; out 40,14 S -4/3 Piston 6,-2; bell 54,50 S; bell 14,46 S; inv M2 L5 SM1 SL2 ML1; holes 28,14 8,16 8,20 40,22 48,22 52,22 14,24 20,24 40,26 4,28 8,28 12,28 46,28 36,30 40,30 54,32 46,34 8,36 20,36 32,36 38,36 46,38 58,38 14,40 32,40 8,42 20,42 46,44 54,44 8,46 20,46 24,46 8,50 16,52 32,52 40,52; sol 8,16=ML 40,22=L 8,28=SL 40,30=SL 8,36=L 20,36=L 32,36=L 46,38=SM 46,44=M"),
        // POWER STATION: 36 pegs, par 9, 1 min solutions, 4 all (1 irreducible), 308670 states
        new GearLevel("POWER STATION", "TWO MOTORS AGAIN", 3, "motor 10,16 M; motor 39,25 M -1/1; out 38,16 rS 4/1 Dynamo 6,-2; out 10,42 M -1/2 Flywheel -5,8; out 33,47 M 1/1 Dynamo -11,-2; bell 30,36 M; inv S3 M3 L2 SM1 SL1 ML1; holes 16,16 20,16 24,16 32,16 53,17 30,20 16,22 10,24 20,24 26,24 30,24 47,25 55,25 12,28 24,28 30,28 18,30 43,31 47,31 53,31 57,31 24,32 39,33 16,34 47,35 10,36 20,36 42,36 37,39 47,39 57,39 25,41 47,43 41,47 53,47 47,49; sol 16,16=S 24,16=L 32,16=SM 10,24=ML 47,25=M 47,31=S 10,36=SL 47,39=L 41,47=M"),
        // GRAND ENGINE: 40 pegs, par 10, 1 min solutions, 10 all (1 irreducible), 169471 states
        new GearLevel("GRAND ENGINE", "THE WHOLE WORKS", 3, "motor 44,45 M; out 22,11 S 9/1 Flywheel 6,-2; out 6,37 M 1/6 Dynamo -5,-12; out 52,33 M -1/1 Dynamo -1,-12; bell 36,25 M; bell 6,13 M; idler 52,51 S; inv S2 M5 L2 SM1 SL2 ML1; holes 14,13 36,13 42,17 12,19 18,19 22,19 26,19 30,19 6,21 44,21 14,23 28,23 44,25 14,31 22,31 30,31 36,33 44,33 28,35 16,37 20,37 36,37 24,39 28,39 32,39 44,39 20,41 36,41 52,41 6,45 12,45 20,45 24,45 28,45 36,45 52,45 28,49 4,51 14,51 36,51; sol 22,19=L 22,31=LM 44,33=M 28,39=SL 44,39=S 6,45=M 12,45=SL 20,45=MS 28,45=M 36,45=M"),
    });
}
