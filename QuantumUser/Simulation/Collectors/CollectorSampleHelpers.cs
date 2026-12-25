using Quantum.BotSDK;

namespace Quantum
{
  public static unsafe class CollectorSampleHelpers
  {
    // Tries to get an existing Collector entity based on the PlayerRef
    public static EntityRef GetCollectorEntity(Frame frame, PlayerRef playerRef)
    {
      var playerLinks = frame.GetComponentIterator<PlayerLink>();
      foreach (var (entity, playerLink) in playerLinks)
      {
        if (playerLink.Ref == playerRef)
        {
          return entity;
        }
      }

      return default;
    }


    public static void SetupAsBot(Frame frame, EntityRef entity)
    {
      // Quantum Godot: Bot SDK 3.10 initializes an agent on its entity, so the components are added with their assets and
      // BotSDKSystem initializes them. The sample did it on local copies, which now fails.
      var blackboardComponent = new AIBlackboardComponent();
      blackboardComponent.Board = frame.RuntimeConfig.CollectorsSampleConfig.ReplacementAIBlackboard;
      frame.Set(entity, blackboardComponent);

      var hfsmAgent = new HFSMAgent();
      hfsmAgent.Data.Root = frame.RuntimeConfig.CollectorsSampleConfig.ReplacementHFSM;
      frame.Set(entity, hfsmAgent);

      // Add the Bot component to store AI relevant data
      frame.Set(entity, default(Bot));

      BotSDKDebuggerSystem.AddToDebugger(frame, entity, hfsmAgent);
    }
  }
}