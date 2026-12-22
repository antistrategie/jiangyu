using Jiangyu.Loader.Templates;
using Xunit;

namespace Jiangyu.Loader.Tests;

public class GameDataLoadOrderTests
{
    // An asset that reaches most of the game's data loads all of it in one piece, unless the
    // rest is in memory by then.
    [Fact]
    public void WhatReachesTheRestOfTheDataLoadsAfterIt()
    {
        var sorted = GameDataLoadOrder.Sort(new[]
        {
            "data/configs/strategy/strategy_config",
            "data/conversations/speakers/tech",
            "data/unitleaders/pilot.achilleas",
            "data/items/dossiers/dossier.pilot",
            "data/skills/active/active.jump",
            "data/entities/units/enemy.pirate",
            "data/items/weapons/weapon.rifle",
            "data/items/accessories/accessory.ammo",
        });

        Assert.Equal(new[]
        {
            "data/items/accessories/accessory.ammo",
            "data/items/weapons/weapon.rifle",
            "data/entities/units/enemy.pirate",
            "data/skills/active/active.jump",
            "data/unitleaders/pilot.achilleas",
            "data/items/dossiers/dossier.pilot",
            "data/configs/strategy/strategy_config",
            "data/conversations/speakers/tech",
        }, sorted);
    }

    // The loading bar moves by these.
    [Fact]
    public void AUnitTakesLongestAndAConversationNextToNoTime()
    {
        var unit = GameDataLoadOrder.Seconds("data/entities/units/enemy.pirate");
        var army = GameDataLoadOrder.Seconds("data/armies/army.pirates");
        var conversation = GameDataLoadOrder.Seconds("data/conversations/speakers/tech");

        Assert.True(unit > army);
        Assert.True(army > 10 * conversation);
    }
}
