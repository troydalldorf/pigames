namespace Shunt.Bits;

/// <summary>
/// Every hand-built room. Shift's 40 are in four yards of ten, easiest first; their shapes (and the
/// sockets, pits and ice) were drawn by hand and the crates placed by tests/ShuntForge, which keeps the
/// hardest layout the solver can still solve. Par is the solver's fewest moves; tests/ShuntSim checks
/// every room solves in exactly that many. Co-op and duel rooms were placed by hand.
/// </summary>
public static class Rooms
{
    public const int RoomsPerYard = 10;
    public static readonly string[] YardNames = { "DOCKSIDE", "SINKHOLES", "COLD STORE", "NIGHT YARD" };

    private static Yard R(string name, int par, bool dark, string picture) => Yard.Parse(picture, name, dark, par);

    public static readonly Yard[] Shift =
    {
        // ---- Dockside ----
        R("LOADING BAY", 13, false, @"
########
#      #
# $  $ #
#@ #.  #
####.  #
   #####"),
        R("NARROW AISLE", 17, false, @"
#######
#.    #
#.#$# #
# $   #
#  #@ #
#######"),
        R("SWITCHYARD", 17, false, @"
  ######
###    #
#. $ # #
#.$  $ #
#.  #@ #
#########"),
        R("FREIGHT SHED", 21, false, @"
#######
# $ ..#
# ##  #
#   #$#
#   $+#
#######"),
        R("CROSSOVER", 59, false, @"
#########
#   # $.#
#   .  .#
###.#$###
#  $@$  #
#   #   #
#########"),
        R("COUPLING", 63, false, @"
  #####
###   #
#   # ##
# #$ $ #
# $ .#@#
### ..##
  #####"),
        R("TURNTABLE", 69, false, @"
  ######
###.   ###
# . ## $.#
#@   .   #
## #$$#$##
 #      #
 ########"),
        R("BAY DOORS", 74, false, @"
########
#.  #  #
#    $ #
## ## .#
# $$ #.#
#@     #
########"),
        R("MARSHALLING", 86, false, @"
##########
#    #   #
#@$#$    #
# $..## ##
## #   . #
# $  $#  #
#.  #  . #
##########"),
        R("RAMP", 94, false, @"
 ########
 #      #
##$##$# #
#    . .#
# #$##$.#
#.@     #
#########"),
        // ---- Sinkholes ----
        R("SINKHOLES", 9, false, @"
#########
#@ $ ^  #
# $ ### #
#   ^ $.#
#########"),
        R("GATE PIT", 20, false, @"
########
# $ ^ .#
#   #$ #
# $^#. #
#@$ #  #
########"),
        R("FOUR CORNERS", 25, false, @"
#########
#.$ # $.#
# ^ # ^ #
#@$     #
# ^ # ^ #
#.$ # $.#
#########"),
        R("LONG DROP", 37, false, @"
##########
# $^   ^.#
#@$#$## $#
# $^   ^.#
##########"),
        R("QUARRY LIFT", 45, false, @"
##########
#   ^ .$@#
# #$### ##
# $^$.^  #
# #$### ##
# $ ^ .  #
##########"),
        R("TWIN DROPS", 48, false, @"
#########
#  .#.  #
# $ ^   #
##$^#^ ##
#     $ #
# @$    #
#########"),
        R("SCREE", 61, false, @"
 ########
 #  ^ . #
##$ # $@#
#  ^$ # #
# $ # ^.#
## $.   #
 ########"),
        R("CRATER", 79, false, @"
 #######
##  .  ##
# $^#^  #
# ^ @ ^ #
# $     #
## # #$##
 # $.  #
 #######"),
        R("SINKFIELD", 92, false, @"
##########
#.^@   ^.#
#  #$# $ #
#  $ $ #$#
#$#   #  #
#.^    ^.#
##########"),
        R("MOAT", 104, false, @"
##########
#  @ #   #
# #$ ^ . #
# $ $#   #
# #$ # . #
#    #.  #
##########"),
        // ---- Cold Store ----
        R("FIRST FROST", 7, false, @"
#######
#  ~~:#
# $=~@#
#  ~~ #
#######"),
        R("THIN ICE", 14, false, @"
##########
#@  ~~~~ #
# $$~~~~^#
#   ~##~ #
#  .~~~~.#
##########"),
        R("TWIN RINKS", 20, false, @"
#########
#  ~~~~ #
# ~=#~= #
# ~:~:~ #
# =~#~= #
# @~~~~ #
#########"),
        R("COLD STORE", 21, false, @"
##########
#   ~~~~ #
#@ $~~:~ #
#   ~~~~ #
#  $ $   #
#        #
##########"),
        R("GLIDE PATH", 25, false, @"
#########
#.~~~~~ #
#  ##  =#
#@$~~~ ~#
# $##  ~#
#.~~~~~ #
#########"),
        R("CHILLER", 31, false, @"
########
#  ~~~ #
# #~=~##
# @~:= #
# #~~= #
#  ~~~.#
########"),
        R("FREEZER AISLE", 32, false, @"
 ########
 #~~~=~@#
##~##~# #
#  =:=  #
##~##~# #
 #~~~~~.#
 ########"),
        R("RINK", 45, false, @"
#########
#  ~~~  #
#  ~:~  #
#$ ~=~$ #
#@ ~~~ .#
#########"),
        R("CRACKED ICE", 51, false, @"
##########
#   ~~~~ #
# $$~^~~ #
##@#=~~~:#
#   ~~~~ #
##########"),
        R("PILLARS", 51, false, @"
##########
#.  =~~  #
# #$~#~ ##
#@$ =:~  #
# # ~#~ ##
#   ~~~ .#
##########"),
        // ---- Night Yard ----
        R("SUMP", 19, true, @"
##########
# $ ^$ . #
# ## ## ##
#  ^ $^$.#
# ## ##$##
#  @^  . #
##########"),
        R("BLACKOUT", 31, true, @"
##########
#   #  . #
# $ ^ $  #
#@$ #  $.#
#   # ##.#
##########"),
        R("NIGHT SHIFT", 36, true, @"
##########
#.   #   #
# $  $ $ #
## ### # #
#.   @  .#
##########"),
        R("DARK PIT", 41, true, @"
#########
#   #   #
# $^$$. #
#   #   #
##### . #
    #  @#
    #####"),
        R("BLACK ICE", 46, true, @"
#########
#@  ~~~ #
# $ ~:~ #
##$#~=~ #
#   ~~~.#
#########"),
        R("LAMP ROOM", 58, true, @"
########
#   # .#
#    $ #
###$## #
#.$    #
#@ #  .#
########"),
        R("LIGHTHOUSE", 81, true, @"
##########
#$  ~~~$.#
# #^~~~# #
# $ ~:~@ #
# #==~^# #
#.  ~~~  #
##########"),
        R("BACK LOT", 82, true, @"
 #########
 #  .#   #
##$# $$# #
#  @ # $ #
#  #. .# #
##   #  .#
 #########"),
        R("ENGINE HOUSE", 85, true, @"
##########
# $.#.   #
# # $ ## #
#   #.   #
## ##$ # #
# $   .$ #
#@ ##. # #
##########"),
        R("SIGNAL BOX", 96, true, @"
##########
#    # ..#
#  #  .$ #
## #$## ##
#  $@$   #
# . #    #
##########"),
    };

    /// <summary>Two robots; pallets need both to push them sideways.</summary>
    public static readonly Yard[] Coop =
    {
        R("TWO HANDS", 0, false, @"
#########
#@  #  &#
# $ . $ #
#  .#.  #
# $   $ #
#   .   #
#########"),
        R("HEAVY LIFT", 0, false, @"
########
#@    &#
#  HH  #
#      #
#  ..  #
########"),
        R("SIDE BY SIDE", 0, false, @"
##########
#@  #   &#
# HH  $  #
#    #   #
# ..   . #
##########"),
        R("LONG LOAD", 0, false, @"
#########
#@  #  &#
# H   . #
# H   . #
#   #   #
# $   . #
#       #
#########"),
        R("SHIFT CHANGE", 0, false, @"
##########
#@      &#
#  ####  #
#  HH  $ #
#   $    #
#  ..  ..#
##########"),
        R("CRANE BAY", 0, false, @"
#########
#@  .  &#
# H # $ #
# H   . #
#   #   #
#.  $   #
#.      #
#########"),
        R("NARROWS", 0, false, @"
##########
#@   #  &#
#  HH#   #
#    $   #
##  ##  ##
#  $     #
#  ..  ..#
##########"),
        R("PALLET JAM", 0, false, @"
##########
#@      &#
# HH  HH #
#        #
#        #
# ..  .. #
##########"),
        R("SKATING", 0, false, @"
##########
#@ ~~~~ &#
#  ~HH~  #
# $~~~~$ #
#  ~~~~  #
#. ~..~ .#
##########"),
        R("BRIDGEWORK", 0, false, @"
##########
#@  ^^  &#
# HH^^   #
#   ^^   #
# $ ^^   #
#  $^^ ..#
##########"),
        R("BIG HAUL", 0, false, @"
###########
#@   #   &#
# HH   HH #
#  $ # $  #
#   . .   #
# ..   .. #
###########"),
        R("LAST TRAIN", 0, false, @"
##########
#@  #   &#
# H  $ # #
# H #  $ #
#   HH   #
#.   #   #
#. # .. .#
#      . #
##########"),
    };

    /// <summary>Orange (player 1, bottom) against blue (player 2, top); each room looks the same from both seats.</summary>
    public static readonly Yard[] Duel =
    {
        R("FACE OFF", 0, false, @"
##########
#&   b  B#
# ##  ## #
# B   b  #
#   ##   #
#  o   O #
# ##  ## #
#O  o   @#
##########"),
        R("CROSSFIRE", 0, false, @"
##########
# O O   &#
#   ##   #
#    b b #
#        #
# o o    #
#   ##   #
#@   B B #
##########"),
        R("SKID ROW", 0, false, @"
##########
#B  &   B#
#   ##   #
# b ~~ b #
#~~~~~~~~#
# o ~~ o #
#   ##   #
#O   @  O#
##########"),
        R("PITFALL", 0, false, @"
##########
#  B &B  #
# #    # #
#  b  b  #
#^  ##  ^#
#  o  o  #
# #    # #
#  O@ O  #
##########"),
        R("CLOSE QUARTERS", 0, false, @"
##########
#  &  ## #
#B#  b   #
#   #  b #
#  O  B  #
# o  #   #
#   o  #O#
# ##  @  #
##########"),
        R("BIG YARD", 0, false, @"
##########
#  &  b B#
#B #  #  #
#B  b  b #
#   ##   #
# o  o  O#
#  #  # O#
#O o  @  #
##########"),
    };

    /// <summary>
    /// Night Run's room shapes: the walls of every Shift room without pits or ice, with nothing in them.
    /// The generator places the sockets and crates afresh each time (and may mirror the shape).
    /// </summary>
    public static readonly string[] NightShapes = Shift
        .Where(y => !y.HasIce && y.Pits.Length == 0)
        .Select(Bare)
        .ToArray();

    private static string Bare(Yard y)
    {
        var rows = new List<string>();
        for (var r = 0; r < y.Height; r++)
        {
            var line = new System.Text.StringBuilder();
            for (var x = 0; x < y.Width; x++)
            {
                var i = y.Index(x, r);
                line.Append(i == y.Start.Bots[0] ? '@' : y.Tiles[i] == Tile.Wall ? '#' : ' ');
            }
            rows.Add(line.ToString().TrimEnd());
        }
        return string.Join('\n', rows);
    }

    /// <summary>A shape turned left to right.</summary>
    public static string Mirror(string shape)
    {
        var rows = shape.Split('\n');
        var w = rows.Max(r => r.Length);
        return string.Join('\n', rows.Select(r => new string(r.PadRight(w).Reverse().ToArray()).TrimEnd()));
    }
}
