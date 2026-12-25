#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System.Collections.Generic;
  using System.Linq;

  /// <summary>An error or warning about a document, with the node it is about.</summary>
  /// <param name="DocumentId">The document the node is in: the compiled one, or a shared tree of it.</param>
  /// <param name="NodeId">The node, or empty when the message is about the whole document.</param>
  public sealed record BotCompilerMessage(bool IsError, string Text, string DocumentId, string NodeId);

  /// <summary>An asset the compiler made.</summary>
  /// <param name="Asset">The asset, with its GUID.</param>
  /// <param name="Name">A name that is unique in the document and a valid file name.</param>
  /// <param name="IsMain">The root, blackboard, blackboard initializer or config, as opposed to an asset of a node.</param>
  public sealed record BotCompiledAsset(AssetObject Asset, string Name, bool IsMain);

  /// <summary>What <see cref="BotCompiler"/> returns. With an error there are no assets.</summary>
  public sealed class BotCompilerResult {
    public readonly List<BotCompiledAsset> Assets = new();
    public readonly List<BotCompilerMessage> Messages = new();

    public bool Success => !Messages.Any(m => m.IsError);
    public AssetObject Root { get; internal set; }
    public AIBlackboard Blackboard { get; internal set; }
    public AIBlackboardInitializer BlackboardInitializer { get; internal set; }
    public AIConfig Config { get; internal set; }
  }
}
#endif
