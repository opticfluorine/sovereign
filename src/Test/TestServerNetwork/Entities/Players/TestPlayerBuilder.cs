// Sovereign Engine
// Copyright (c) 2026 opticfluorine
// 
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
// 
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
// 
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.

using System;
using System.Numerics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Sovereign.EngineCore.Components.Types;
using Sovereign.EngineCore.Configuration;
using Sovereign.EngineCore.Entities;
using Sovereign.Persistence.Database;
using Sovereign.Persistence.Database.Queries;
using Sovereign.Persistence.Players;
using Sovereign.ServerCore.Configuration;
using Xunit;

namespace Sovereign.ServerNetwork.Entities.Players;

/// <summary>
///     Tests for the new player builder's admin grant behavior.
/// </summary>
public sealed class TestPlayerBuilder
{
    /// <summary>
    ///     Tests that the default configuration does not grant the admin role to new players.
    /// </summary>
    [Fact]
    public void TryCreatePlayer_AdminByDefaultFalse_DoesNotGrantAdmin()
    {
        var (playerBuilder, entityBuilder) = CreatePlayerBuilder(false);

        var created = playerBuilder.TryCreatePlayer("TestPlayer", Guid.NewGuid(), out _);

        Assert.True(created);
        entityBuilder.Verify(b => b.Admin(), Times.Never);
    }

    /// <summary>
    ///     Tests that enabling the option grants the admin role to new players.
    /// </summary>
    [Fact]
    public void TryCreatePlayer_AdminByDefaultTrue_GrantsAdmin()
    {
        var (playerBuilder, entityBuilder) = CreatePlayerBuilder(true);

        var created = playerBuilder.TryCreatePlayer("TestPlayer", Guid.NewGuid(), out _);

        Assert.True(created);
        entityBuilder.Verify(b => b.Admin(), Times.Once);
    }

    /// <summary>
    ///     Creates a player builder backed by a stub persistence layer and entity builder.
    /// </summary>
    /// <param name="adminByDefault">Whether new players should be granted admin by default.</param>
    /// <returns>Player builder and the entity builder it uses.</returns>
    private static (PlayerBuilder, Mock<IEntityBuilder>) CreatePlayerBuilder(bool adminByDefault)
    {
        var playerExists = new Mock<IPlayerExistsQuery>();
        playerExists.Setup(q => q.PlayerExists(It.IsAny<string>())).Returns(false);

        var provider = new Mock<IPersistenceProvider>();
        provider.Setup(p => p.PlayerExistsQuery).Returns(playerExists.Object);

        var entityBuilder = new Mock<IEntityBuilder>();
        entityBuilder.Setup(b => b.EntityType(It.IsAny<EntityType>()))
            .Returns(entityBuilder.Object);
        entityBuilder.Setup(b => b.Account(It.IsAny<Guid>())).Returns(entityBuilder.Object);
        entityBuilder.Setup(b => b.Name(It.IsAny<string>())).Returns(entityBuilder.Object);
        entityBuilder.Setup(b => b.PlayerCharacter()).Returns(entityBuilder.Object);
        entityBuilder.Setup(b => b.Positionable(It.IsAny<Vector3>())).Returns(entityBuilder.Object);
        entityBuilder.Setup(b => b.Drawable(It.IsAny<Vector2>())).Returns(entityBuilder.Object);
        entityBuilder.Setup(b => b.Physics()).Returns(entityBuilder.Object);
        entityBuilder.Setup(b => b.BoundingBox(It.IsAny<BoundingBox>())).Returns(entityBuilder.Object);
        entityBuilder.Setup(b => b.CastShadows(It.IsAny<Shadow>())).Returns(entityBuilder.Object);
        entityBuilder.Setup(b => b.AnimatedSprite(It.IsAny<int>())).Returns(entityBuilder.Object);
        entityBuilder.Setup(b => b.Level(It.IsAny<int>())).Returns(entityBuilder.Object);
        entityBuilder.Setup(b => b.Experience(It.IsAny<int>())).Returns(entityBuilder.Object);
        entityBuilder.Setup(b => b.Admin()).Returns(entityBuilder.Object);
        entityBuilder.Setup(b => b.Parent(It.IsAny<ulong>())).Returns(entityBuilder.Object);
        entityBuilder.Setup(b => b.EquipmentType(It.IsAny<EquipmentType>()))
            .Returns(entityBuilder.Object);
        entityBuilder.Setup(b => b.Build()).Returns(0x1000UL);

        var entityFactory = new Mock<IEntityFactory>();
        entityFactory.Setup(f => f.GetBuilder(It.IsAny<EntityCategory>(), It.IsAny<bool>()))
            .Returns(entityBuilder.Object);

        var playerServices = new PersistencePlayerServices(provider.Object);
        var newPlayersOptions = Options.Create(new NewPlayersOptions
        {
            AnimatedSprite = 221,
            AdminByDefault = adminByDefault
        });
        var inventoryOptions = Options.Create(new InventoryOptions { NewPlayerDefaultSlots = 0 });

        var playerBuilder = new PlayerBuilder(playerServices, entityFactory.Object,
            newPlayersOptions, inventoryOptions, NullLogger<PlayerBuilder>.Instance);

        return (playerBuilder, entityBuilder);
    }
}
