namespace Quantum
{
    using System;
    using Photon.Deterministic;

    /// <summary>The settings of the Collectors sample, as in Photon's Bot SDK sample project.</summary>
    [Serializable]
    public struct CollectorsSampleRuntimeConfig
    {
        /// <summary>The prototype of a collectible.</summary>
        public AssetRef<EntityPrototype> CollectiblePrototype;

        /// <summary>The prototype spawned for a player, without any bot component.</summary>
        public AssetRef<EntityPrototype> PlayerCollectorPrototype;

        /// <summary>The HFSM that takes over a disconnected player or fills the room.</summary>
        public AssetRef<HFSMRoot> ReplacementHFSM;

        /// <summary>The blackboard of <see cref="ReplacementHFSM"/>.</summary>
        public AssetRef<AIBlackboard> ReplacementAIBlackboard;

        /// <summary>Whether a bot replaces a player who disconnects.</summary>
        public bool ReplaceOnDisconnect;

        /// <summary>Whether bots fill the room when too few players joined.</summary>
        public bool FillRoom;

        /// <summary>The seconds to wait for players before bots fill the room.</summary>
        public FP FillRoomCooldown;

        /// <summary>Bots created at the start, independent of the other two features.</summary>
        public AssetRef<EntityPrototype>[] Bots;
    }

    /// <summary>The settings of the Spellcaster sample.</summary>
    [Serializable]
    public struct SpellcasterSampleRuntimeConfig
    {
        /// <summary>The blackboard of the spellcaster's utility agent.</summary>
        public AssetRef<AIBlackboard> UTBlackboard;
    }

    public partial class RuntimeConfig
    {
        public CollectorsSampleRuntimeConfig CollectorsSampleConfig = new() { Bots = Array.Empty<AssetRef<EntityPrototype>>() };
        public SpellcasterSampleRuntimeConfig SpellcasterSampleConfig;

        partial void SerializeUserData(BitStream stream)
        {
            stream.Serialize(ref CollectorsSampleConfig.CollectiblePrototype);
            stream.Serialize(ref CollectorsSampleConfig.PlayerCollectorPrototype);
            stream.Serialize(ref CollectorsSampleConfig.ReplacementHFSM);
            stream.Serialize(ref CollectorsSampleConfig.ReplacementAIBlackboard);
            stream.Serialize(ref CollectorsSampleConfig.ReplaceOnDisconnect);
            stream.Serialize(ref CollectorsSampleConfig.FillRoom);
            stream.Serialize(ref CollectorsSampleConfig.FillRoomCooldown);

            stream.SerializeArrayLength(ref CollectorsSampleConfig.Bots);
            for (int i = 0; i < CollectorsSampleConfig.Bots.Length; i++)
            {
                stream.Serialize(ref CollectorsSampleConfig.Bots[i].Id.Value);
            }

            stream.Serialize(ref SpellcasterSampleConfig.UTBlackboard);
        }
    }
}
