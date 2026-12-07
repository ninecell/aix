namespace SerBench;

// 消息形状：游戏协议里最常见的几种。所有格式共用这一份数据，保证比的是同一份内容。
// 数值范围都写在 Sample 里——体积对比对取值范围极敏感（varint 编码小整数省、大整数不省）。

public sealed record MoveMsg(long Id, float X, float Y, float Z, float Yaw, int Seq);

public sealed record EntityMsg(long Id, int Type, float X, float Y, float Z, int Hp);

public sealed record AoiMsg(IReadOnlyList<EntityMsg> Entities);

public sealed record ChatMsg(long Uid, string Name, string Text, long Time, int Channel);

public sealed record ItemMsg(long Uid, int CfgId, int Count, int Level, int Quality);

public sealed record BagMsg(IReadOnlyList<ItemMsg> Items);

public sealed record RankEntryMsg(int Rank, string Name, long Score, int Avatar);

public sealed record RankMsg(IReadOnlyList<RankEntryMsg> Entries);

public sealed record MapMsg(int[] Tiles);

public static class Sample
{
    public const int AoiCount = 40;
    public const int BagCount = 100;
    public const int RankCount = 50;
    public const int MapCount = 1024;
    public const int Seed = 20261202;

    public static readonly MoveMsg Move;
    public static readonly AoiMsg Aoi;
    public static readonly ChatMsg Chat;
    public static readonly BagMsg Bag;
    public static readonly RankMsg Rank;
    public static readonly MapMsg Map;

    static Sample()
    {
        var rnd = new Random(Seed);

        Move = new MoveMsg(NextId(rnd), NextCoord(rnd), NextCoord(rnd), NextCoord(rnd), NextYaw(rnd), rnd.Next(0, 1_000_000));

        Aoi = new AoiMsg(Enumerable.Range(0, AoiCount).Select(_ => NextEntity(rnd)).ToArray());
        Bag = new BagMsg(Enumerable.Range(0, BagCount).Select(_ => new ItemMsg(
            NextId(rnd), rnd.Next(1001, 90_000), rnd.Next(1, 999), rnd.Next(1, 200), rnd.Next(1, 6))).ToArray());

        var names = new[] { "小白", "Dragon", "夜雨声烦", "Kirito", "张大侠", "StarLord", "阿狸", "Michael", "逍遥子", "Luna" };
        Rank = new RankMsg(Enumerable.Range(0, RankCount).Select(i => new RankEntryMsg(
            i + 1, names[rnd.Next(names.Length)], rnd.Next(1_000, 5_000_000), rnd.Next(1, 200))).ToArray());

        // 28 个中日韩字符(UTF-8 各 3 字节) + 1 空格 + 8 个 ASCII = 93 字节
        Chat = new ChatMsg(NextId(rnd), "剑圣小明", "今晚八点攻城战开始，大家集合到主城东门集合，记得带好药水 abcd1234",
            1_760_000_000L + rnd.Next(0, 100_000_000), rnd.Next(1, 10));

        Map = new MapMsg(Enumerable.Range(0, MapCount).Select(_ => rnd.Next(0, 65_536)).ToArray());
    }

    public static EntityMsg NextEntity(Random rnd) =>
        new(NextId(rnd), rnd.Next(1, 60), NextCoord(rnd), NextCoord(rnd), NextCoord(rnd), rnd.Next(0, 100_000));

    // 实体/物品 uid：1e6 ~ 2e9，varint 下 4~5 字节（定长编码恒 8 字节）
    public static long NextId(Random rnd) => 1_000_000L + rnd.Next(1, 2_000_000_000);

    // 世界坐标：-3000 ~ 3000 米，float 精度
    public static float NextCoord(Random rnd) => (float)(rnd.NextDouble() * 6000 - 3000);

    public static float NextYaw(Random rnd) => (float)(rnd.NextDouble() * Math.PI * 2);

    public static bool Same(MoveMsg m, long id, double x, double y, double z, double yaw, long seq) =>
        m.Id == id && m.X == (float)x && m.Y == (float)y && m.Z == (float)z && m.Yaw == (float)yaw && m.Seq == seq;
}
