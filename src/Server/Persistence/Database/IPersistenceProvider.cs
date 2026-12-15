/*
 * Sovereign Engine
 * Copyright (c) 2019 opticfluorine
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * You should have received a copy of the GNU General Public License
 * along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */

using System;
using System.Data;
using System.Numerics;
using Sovereign.EngineCore.Components.Types;
using Sovereign.Persistence.Database.Queries;

namespace Sovereign.Persistence.Database;

/// <summary>
///     Interface implemented by persistence providers.
/// </summary>
public interface IPersistenceProvider : IDisposable
{
    /// <summary>
    ///     Database connection.
    /// </summary>
    IDbConnection Connection { get; }

    /// <summary>
    ///     Transaction lock.
    /// </summary>
    ITransactionLock TransactionLock { get; }

    /// <summary>
    ///     IMigrationQuery for this persistence provider.
    /// </summary>
    IMigrationQuery MigrationQuery { get; }

    /// <summary>
    ///     INextPersistedIdQuery for this persistence provider.
    /// </summary>
    INextPersistedIdQuery NextPersistedIdQuery { get; }

    /// <summary>
    ///     IRetrieveAllTemplatesQuery for this persistence provider.
    /// </summary>
    IRetrieveAllTemplatesQuery RetrieveAllTemplatesQuery { get; }

    /// <summary>
    ///     IAddAccountQuery for this persistence provider.
    /// </summary>
    IAddAccountQuery AddAccountQuery { get; }

    /// <summary>
    ///     IRetrieveAccountQuery for this persistence provider.
    /// </summary>
    IRetrieveAccountQuery RetrieveAccountQuery { get; }

    /// <summary>
    ///     IRetrieveAccountWithAuthQUery for this persistence provider.
    /// </summary>
    IRetrieveAccountWithAuthQuery RetrieveAccountWithAuthQuery { get; }

    /// <summary>
    ///     IGetAccountForUsernameQuery for this persistence provider.
    /// </summary>
    IGetAccountForUsernameQuery GetAccountForUsernameQuery { get; }

    /// <summary>
    ///     IUpdateAccountPasswordQuery for this persistence provider.
    /// </summary>
    IUpdateAccountPasswordQuery UpdateAccountPasswordQuery { get; }

    /// <summary>
    ///     IRetrieveEntityQuery for this persistence provider.
    /// </summary>
    IRetrieveEntityQuery RetrieveEntityQuery { get; }

    /// <summary>
    ///     IRetrieveRangeQuery for this persistence provider.
    /// </summary>
    IRetrieveRangeQuery RetrieveRangeQuery { get; }

    /// <summary>
    ///     IAddEntityQuery for this persistence provider.
    /// </summary>
    IAddEntityQuery AddEntityQuery { get; }

    /// <summary>
    ///     IRemoveEntityQuery for this persistence provider.
    /// </summary>
    IRemoveEntityQuery RemoveEntityQuery { get; }

    /// <summary>
    ///     ISetTemplateQuery for this persistence provider.
    /// </summary>
    ISetTemplateQuery SetTemplateQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for the Position component.
    /// </summary>
    IAddComponentQuery<Kinematics> AddPositionQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for the Position component.
    /// </summary>
    IModifyComponentQuery<Kinematics> ModifyPositionQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for the Position component.
    /// </summary>
    IRemoveComponentQuery RemovePositionQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for the BlockTile component.
    /// </summary>
    IAddComponentQuery<BlockTile> AddBlockTileQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for the BlockTile component.
    /// </summary>
    IModifyComponentQuery<BlockTile> ModifyBlockTileQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for the BlockTile component.
    /// </summary>
    IRemoveComponentQuery RemoveBlockTileQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for the PlayerCharacter tag.
    /// </summary>
    IAddComponentQuery<bool> AddPlayerCharacterQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for the PlayerCharacter tag.
    /// </summary>
    IModifyComponentQuery<bool> ModifyPlayerCharacterQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for the PlayerCharacter tag.
    /// </summary>
    IRemoveComponentQuery RemovePlayerCharacterQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for the Name component.
    /// </summary>
    IAddComponentQuery<string> AddNameQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for the Name component.
    /// </summary>
    IModifyComponentQuery<string> ModifyNameQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for the Name component.
    /// </summary>
    IRemoveComponentQuery RemoveNameQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for the Account component.
    /// </summary>
    IAddComponentQuery<Guid> AddAccountComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for the Account component.
    /// </summary>
    IModifyComponentQuery<Guid> ModifyAccountComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for the Account component.
    /// </summary>
    IRemoveComponentQuery RemoveAccountComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for the Parent component.
    /// </summary>
    IAddComponentQuery<ulong> AddParentComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for the Parent component.
    /// </summary>
    IModifyComponentQuery<ulong> ModifyParentComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for the Parent component.
    /// </summary>
    IRemoveComponentQuery RemoveParentComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for the Drawable tag.
    /// </summary>
    IAddComponentQuery<Vector2> AddDrawableComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for the Drawable tag.
    /// </summary>
    IModifyComponentQuery<Vector2> ModifyDrawableComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for the Drawable tag.
    /// </summary>
    IRemoveComponentQuery RemoveDrawableComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for the AnimatedSprite component.
    /// </summary>
    IAddComponentQuery<int> AddAnimatedSpriteComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for the AnimatedSprite component.
    /// </summary>
    IModifyComponentQuery<int> ModifyAnimatedSpriteComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for the AnimatedSprite component.
    /// </summary>
    IRemoveComponentQuery RemoveAnimatedSpriteComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for Orientation component.
    /// </summary>
    IAddComponentQuery<Orientation> AddOrientationComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for Orientation component.
    /// </summary>
    IModifyComponentQuery<Orientation> ModifyOrientationComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for Orientation component.
    /// </summary>
    IRemoveComponentQuery RemoveOrientationComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for Admin tag.
    /// </summary>
    IAddComponentQuery<bool> AddAdminComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for Admin tag.
    /// </summary>
    IModifyComponentQuery<bool> ModifyAdminComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for Admin tag.
    /// </summary>
    IRemoveComponentQuery RemoveAdminComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for CastBlockShadows tag.
    /// </summary>
    IAddComponentQuery<bool> AddCastBlockShadowsComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for CastBlockShadows tag.
    /// </summary>
    IModifyComponentQuery<bool> ModifyCastBlockShadowsComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for CastBlockShadows tag.
    /// </summary>
    IRemoveComponentQuery RemoveCastBlockShadowsComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for PointLightSource component.
    /// </summary>
    IAddComponentQuery<PointLight> AddPointLightSourceComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for PointLightSource component.
    /// </summary>
    IModifyComponentQuery<PointLight> ModifyPointLightSourceComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for PointLightSource component.
    /// </summary>
    IRemoveComponentQuery RemovePointLightSourceComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for the Physics tag.
    /// </summary>
    IAddComponentQuery<bool> AddPhysicsComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for the Physics tag.
    /// </summary>
    IModifyComponentQuery<bool> ModifyPhysicsComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for the Physics tag.
    /// </summary>
    IRemoveComponentQuery RemovePhysicsComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for the BoundingBox component.
    /// </summary>
    IAddComponentQuery<BoundingBox> AddBoundingBoxComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for the BoundingBox component.
    /// </summary>
    IModifyComponentQuery<BoundingBox> ModifyBoundingBoxComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for the BoundingBox component.
    /// </summary>
    IRemoveComponentQuery RemoveBoundingBoxComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for CastShadows component.
    /// </summary>
    IAddComponentQuery<Shadow> AddCastShadowsComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for CastShadows component.
    /// </summary>
    IModifyComponentQuery<Shadow> ModifyCastShadowsComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for CastShadows component.
    /// </summary>
    IRemoveComponentQuery RemoveCastShadowsComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for EntityType component.
    /// </summary>
    IAddComponentQuery<EntityType> AddEntityTypeComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for EntityType component.
    /// </summary>
    IModifyComponentQuery<EntityType> ModifyEntityTypeComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for EntityType component.
    /// </summary>
    IRemoveComponentQuery RemoveEntityTypeComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for ServerOnly tag.
    /// </summary>
    IAddComponentQuery<bool> AddServerOnlyComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for ServerOnly tag.
    /// </summary>
    IModifyComponentQuery<bool> ModifyServerOnlyComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for ServerOnly tag.
    /// </summary>
    IRemoveComponentQuery RemoveServerOnlyComponentQuery { get; }

    IAddComponentQuery<bool> AddStackableComponentQuery { get; }

    IModifyComponentQuery<bool> ModifyStackableComponentQuery { get; }

    IRemoveComponentQuery RemoveStackableComponentQuery { get; }

    IAddComponentQuery<uint> AddQuantityComponentQuery { get; }

    IModifyComponentQuery<uint> ModifyQuantityComponentQuery { get; }

    IRemoveComponentQuery RemoveQuantityComponentQuery { get; }

    IAddComponentQuery<ItemUse> AddItemUseComponentQuery { get; }

    IModifyComponentQuery<ItemUse> ModifyItemUseComponentQuery { get; }

    IRemoveComponentQuery RemoveItemUseComponentQuery { get; }

    IAddComponentQuery<NpcFlag> AddNpcFlagsComponentQuery { get; }

    IModifyComponentQuery<NpcFlag> ModifyNpcFlagsComponentQuery { get; }

    IRemoveComponentQuery RemoveNpcFlagsComponentQuery { get; }

    IAddComponentQuery<PlayerFlag> AddPlayerFlagsComponentQuery { get; }

    IModifyComponentQuery<PlayerFlag> ModifyPlayerFlagsComponentQuery { get; }

    IRemoveComponentQuery RemovePlayerFlagsComponentQuery { get; }

    IAddComponentQuery<float> AddUseRangeComponentQuery { get; }

    IModifyComponentQuery<float> ModifyUseRangeComponentQuery { get; }

    IRemoveComponentQuery RemoveUseRangeComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for the Health component.
    /// </summary>
    IAddComponentQuery<Vital> AddHealthComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for the Health component.
    /// </summary>
    IModifyComponentQuery<Vital> ModifyHealthComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for the Health component.
    /// </summary>
    IRemoveComponentQuery RemoveHealthComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for the Stamina component.
    /// </summary>
    IAddComponentQuery<Vital> AddStaminaComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for the Stamina component.
    /// </summary>
    IModifyComponentQuery<Vital> ModifyStaminaComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for the Stamina component.
    /// </summary>
    IRemoveComponentQuery RemoveStaminaComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for the Mana component.
    /// </summary>
    IAddComponentQuery<Vital> AddManaComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for the Mana component.
    /// </summary>
    IModifyComponentQuery<Vital> ModifyManaComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for the Mana component.
    /// </summary>
    IRemoveComponentQuery RemoveManaComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for the Stats component.
    /// </summary>
    IAddComponentQuery<Stats> AddStatsComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for the Stats component.
    /// </summary>
    IModifyComponentQuery<Stats> ModifyStatsComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for the Stats component.
    /// </summary>
    IRemoveComponentQuery RemoveStatsComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for the EquipmentType component.
    /// </summary>
    IAddComponentQuery<EquipmentType> AddEquipmentTypeComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for the EquipmentType component.
    /// </summary>
    IModifyComponentQuery<EquipmentType> ModifyEquipmentTypeComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for the EquipmentType component.
    /// </summary>
    IRemoveComponentQuery RemoveEquipmentTypeComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for the Level component.
    /// </summary>
    IAddComponentQuery<int> AddLevelComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for the Level component.
    /// </summary>
    IModifyComponentQuery<int> ModifyLevelComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for the Level component.
    /// </summary>
    IRemoveComponentQuery RemoveLevelComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for the Experience component.
    /// </summary>
    IAddComponentQuery<int> AddExperienceComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for the Experience component.
    /// </summary>
    IModifyComponentQuery<int> ModifyExperienceComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for the Experience component.
    /// </summary>
    IRemoveComponentQuery RemoveExperienceComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for the RadiantData component.
    /// </summary>
    IAddComponentQuery<RadiantData> AddRadiantDataComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for the RadiantData component.
    /// </summary>
    IModifyComponentQuery<RadiantData> ModifyRadiantDataComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for the RadiantData component.
    /// </summary>
    IRemoveComponentQuery RemoveRadiantDataComponentQuery { get; }

    /// <summary>
    ///     IAddComponentQuery for the AttackDetails component.
    /// </summary>
    IAddComponentQuery<AttackDetails> AddAttackDetailsComponentQuery { get; }

    /// <summary>
    ///     IModifyComponentQuery for the AttackDetails component.
    /// </summary>
    IModifyComponentQuery<AttackDetails> ModifyAttackDetailsComponentQuery { get; }

    /// <summary>
    ///     IRemoveComponentQuery for the AttackDetails component.
    /// </summary>
    IRemoveComponentQuery RemoveAttackDetailsComponentQuery { get; }

    /// <summary>
    ///     IPlayerExistsQuery for this persistence provider.
    /// </summary>
    IPlayerExistsQuery PlayerExistsQuery { get; }

    /// <summary>
    ///     IGetAccountForPlayerQuery for this persistence provider.
    /// </summary>
    IGetAccountForPlayerQuery GetAccountForPlayerQuery { get; }

    /// <summary>
    ///     IListPlayersQuery for this persistence provider.
    /// </summary>
    IListPlayersQuery ListPlayersQuery { get; }

    /// <summary>
    ///     IListPlayersWithAdminQuery for this persistence provider.
    /// </summary>
    IListPlayersWithAdminQuery ListPlayersWithAdminQuery { get; }

    /// <summary>
    ///     IPlayerCharacterDeletedQuery for this persistence provider.
    /// </summary>
    IPlayerCharacterDeletedQuery PlayerCharacterDeletedQuery { get; }

    /// <summary>
    ///     IListAccountsQuery for this persistence provider.
    /// </summary>
    IListAccountsQuery ListAccountsQuery { get; }

    /// <summary>
    ///     IDeletePlayerQuery for this persistence provider.
    /// </summary>
    IDeletePlayerQuery DeletePlayerQuery { get; }

    /// <summary>
    ///     IAddAdminRoleQuery for this persistence provider.
    /// </summary>
    IAddAdminRoleQuery AddAdminRoleQuery { get; }

    /// <summary>
    ///     IRemoveAdminRoleQuery for this persistence provider.
    /// </summary>
    IRemoveAdminRoleQuery RemoveAdminRoleQuery { get; }

    /// <summary>
    ///     IGetAccountForPlayerNameQuery for this persistence provider.
    /// </summary>
    IGetAccountForPlayerNameQuery GetAccountForPlayerNameQuery { get; }

    /// <summary>
    ///     IAddBanQuery for this persistence provider.
    /// </summary>
    IAddBanQuery AddBanQuery { get; }

    /// <summary>
    ///     IRemoveBansForAccountQuery for this persistence provider.
    /// </summary>
    IRemoveBansForAccountQuery RemoveBansForAccountQuery { get; }

    /// <summary>
    ///     ISoftDeleteExpiredBansQuery for this persistence provider.
    /// </summary>
    ISoftDeleteExpiredBansQuery SoftDeleteExpiredBansQuery { get; }

    /// <summary>
    ///     IGetActiveBansForAccountQuery for this persistence provider.
    /// </summary>
    IGetActiveBansForAccountQuery GetActiveBansForAccountQuery { get; }

    /// <summary>
    ///     IListActiveBansQuery for this persistence provider.
    /// </summary>
    IListActiveBansQuery ListActiveBansQuery { get; }

    /// <summary>
    ///     IGetWorldSegmentBlockDataQuery for this persistence provider.
    /// </summary>
    IGetWorldSegmentBlockDataQuery GetWorldSegmentBlockDataQuery { get; }

    /// <summary>
    ///     ISetWorldSegmentBlockDataQuery for this persistence provider.
    /// </summary>
    ISetWorldSegmentBlockDataQuery SetWorldSegmentBlockDataQuery { get; }

    /// <summary>
    ///     IDeleteWorldSegmentBlockDataInRangeQuery for this persistence provider.
    /// </summary>
    IDeleteWorldSegmentBlockDataInRangeQuery DeleteWorldSegmentBlockDataInRangeQuery { get; }

    /// <summary>
    ///     IGetSegmentFlagsQuery for this persistence provider.
    /// </summary>
    IGetSegmentFlagsQuery GetSegmentFlagsQuery { get; }

    /// <summary>
    ///     IGetSegmentFlagsInRangeQuery for this persistence provider.
    /// </summary>
    IGetSegmentFlagsInRangeQuery GetSegmentFlagsInRangeQuery { get; }

    /// <summary>
    ///     ISetSegmentFlagsQuery for this persistence provider.
    /// </summary>
    ISetSegmentFlagsQuery SetSegmentFlagsQuery { get; }

    /// <summary>
    ///     IBulkAddEntitiesQuery for this persistence provider.
    /// </summary>
    IBulkAddEntitiesQuery BulkAddEntitiesQuery { get; }

    /// <summary>
    ///     IDeleteWorldGenDecorationsInRangeQuery for this persistence provider.
    /// </summary>
    IDeleteWorldGenDecorationsInRangeQuery DeleteWorldGenDecorationsInRangeQuery { get; }

    /// <summary>
    ///     IGetGlobalKeyValuePairsQuery for this persistence provider.
    /// </summary>
    IGetGlobalKeyValuePairsQuery GetGlobalKeyValuePairsQuery { get; }

    /// <summary>
    ///     IUpdateGlobalKeyValuePairQuery for this persistence provider.
    /// </summary>
    IUpdateGlobalKeyValuePairQuery UpdateGlobalKeyValuePairQuery { get; }

    /// <summary>
    ///     IRemoveGlobalKeyValuePairQuery for this persistence provider.
    /// </summary>
    IRemoveGlobalKeyValuePairQuery RemoveGlobalKeyValuePairQuery { get; }

    /// <summary>
    ///     IUpdateEntityKeyValueQuery for this persistence provider.
    /// </summary>
    IUpdateEntityKeyValueQuery UpdateEntityKeyValueQuery { get; }

    /// <summary>
    ///     IRemoveEntityKeyValueQuery for this persistence provider.
    /// </summary>
    IRemoveEntityKeyValueQuery RemoveEntityKeyValueQuery { get; }

    /// <summary>
    ///     IGetSegmentKeyValuesQuery for this persistence provider.
    /// </summary>
    IGetSegmentKeyValuesQuery GetSegmentKeyValuesQuery { get; }

    /// <summary>
    ///     ISetSegmentKeyValueQuery for this persistence provider.
    /// </summary>
    ISetSegmentKeyValueQuery SetSegmentKeyValueQuery { get; }

    /// <summary>
    ///     IRemoveSegmentKeyValueQuery for this persistence provider.
    /// </summary>
    IRemoveSegmentKeyValueQuery RemoveSegmentKeyValueQuery { get; }
}
