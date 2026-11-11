using Aix.Core.Service;
using Xunit;

namespace Aix.Core.Tests.Service;

[Service(Kind = "Tests.RaceService")]
internal sealed class RaceService : ServiceBase;

// 两个线程同时 New 同一个实例: 只能有一个成功,另一个报错(撞在哪个门口看运气), 登记表里留下的是成功的那个
[Collection(ServicesCollection.Name)]
public sealed class NewRaceTests
{
    private const string Kind = "Tests.RaceService";

    public NewRaceTests()
    {
        if (!Meta.Get<RaceService>(out _)) Meta.Add(Meta.Resolve<RaceService>());
    }

    [Fact]
    public async Task 两个线程同时New同一个实例_只有一个成功()
    {
        // 竞争不是每轮都能撞上, 多跑几轮
        for (var round = 0; round < 200; round++)
        {
            var id = Identity.Of($"race-{round}");
            using var start = new Barrier(2);
            var outcomes = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run<object?>(() =>
            {
                if (!start.SignalAndWait(TimeSpan.FromSeconds(5)))
                    throw new TimeoutException("the other thread never reached the start line");
                try
                {
                    return Services.New<RaceService>(id);
                }
                catch (Exception e)
                {
                    return e;
                }
            })));

            var winner = Assert.Single(outcomes.OfType<Reference>());
            var loser = Assert.Single(outcomes.OfType<Exception>());
            // 输家的报错有两副面孔,撞在哪一格就看运气:
            // 赢家登记完才到 = Exists 预检拦下("already exists");真正撞车 = 构造期登记抢输("duplicated service kind")
            Assert.True(
                loser.Message.Contains("already exists") || loser.Message.Contains("duplicated"),
                $"unexpected loser message: {loser.Message}");
            Assert.Same(winner, Reference.Get(Kind, id));
        }
    }
}
