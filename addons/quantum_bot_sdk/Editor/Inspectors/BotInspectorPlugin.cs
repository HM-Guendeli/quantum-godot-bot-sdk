#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using Godot;
  using Quantum.Editor;
  using GDictionary = Godot.Collections.Dictionary;

  /// <summary>
  /// Shows an <see cref="AIConfig"/> as a list of its values under their own names, with buttons to follow its default config,
  /// and the entries of an <see cref="AIBlackboard"/> on one line each.
  /// </summary>
  [Tool]
  public partial class BotInspectorPlugin : EditorInspectorPlugin {
    const string Pairs = nameof(AIConfig.KeyValuePairs);
    const string Entries = nameof(AIBlackboard.Entries);

    public override bool _CanHandle(GodotObject @object) => @object is QuantumAsset { Object: AIConfig or AIBlackboard };

    public override bool _ParseProperty(GodotObject @object, Variant.Type type, string name, PropertyHint hintType, string hintString,
      PropertyUsageFlags usageFlags, bool wide) {
      switch (((QuantumAsset)@object).Object) {
        case AIConfig config when name == nameof(AIConfig.DefaultConfig):
          ShowConfig((QuantumAsset)@object, config);
          return true;
        case AIConfig:
          return name.StartsWith(Pairs + "/", StringComparison.Ordinal);
        case AIBlackboard blackboard when name == nameof(AIBlackboard.InitializerRef):
          ShowEntries(blackboard);
          return false;
        default:
          return name.StartsWith(Entries + "/", StringComparison.Ordinal);
      }
    }

    void ShowConfig(QuantumAsset asset, AIConfig config) {
      var isDefault = config.DefaultConfig.Id.Value == asset.Guid;
      if (isDefault) {
        AddText("The default values, compiled from an AI document. Change them there: compiling it writes this file again.");
      } else {
        AddPropertyEditor(nameof(AIConfig.DefaultConfig), new AssetRefProperty(typeof(AIConfig).FullName));
        var buttons = new HBoxContainer();
        AddButton(buttons, "Update Config", "Adds the values that the default config has got since, and removes those it no longer has", asset, BotConfigValues.Update);
        AddButton(buttons, "Reset to Default", "Takes over all values of the default config", asset, (_, defaults) => BotConfigValues.Reset(defaults));
        AddCustomControl(buttons);
        if (config.KeyValuePairs.Count == 0) {
          AddText("Pick the default config of an AI document, then press Update Config.");
        }
      }
      var properties = new Godot.Collections.Array<GDictionary>();
      AssetPropertyCodec.AppendProperties(config, "", properties);
      for (var i = 0; i < config.KeyValuePairs.Count; ++i) {
        var pair = config.KeyValuePairs[i];
        var path = $"{Pairs}/{i}/Value/{BotConfigValues.FieldOf(pair.Type)}";
        foreach (var info in properties) {
          var name = info["name"].AsString();
          if (name == path || name.StartsWith(path + "/", StringComparison.Ordinal)) {
            var editor = New((Variant.Type)info["type"].AsInt32(), name, (PropertyHint)info.GetValueOrDefault("hint", 0).AsInt32(), info.GetValueOrDefault("hint_string", "").AsString());
            AddPropertyEditor(name, editor, false, pair.Key + name[path.Length..].Replace('/', ' '));
          }
        }
      }
      HideGroup(1);
    }

    void ShowEntries(AIBlackboard blackboard) {
      HideGroup(-1);
      var count = $"{Entries}/count";
      AddPropertyEditor(count, New(Variant.Type.Int, count, PropertyHint.None, ""), false, "Entries");
      for (var i = 0; i < (blackboard.Entries?.Length ?? 0); ++i) {
        var (key, type) = ($"{Entries}/{i}/Key/Key", $"{Entries}/{i}/Type");
        AddPropertyEditorForMultipleProperties(i.ToString(), new[] { key, type }, new BotEntryProperty(key, type));
      }
    }

    /// <summary>Hides the empty group that Godot makes for the properties hidden here: the control before or after this place.</summary>
    void HideGroup(int step) {
      var place = new Control();
      place.Ready += () => Callable.From(() => {
        if (GodotObject.IsInstanceValid(place) && place.GetParent() is { } parent && place.GetIndex() + step is >= 0 and var index && index < parent.GetChildCount()
          && parent.GetChild(index) is Control group && group is not EditorProperty) {
          group.Visible = false;
        }
      }).CallDeferred();
      AddCustomControl(place);
    }

    // Without an object: with one, Godot would ask this plugin again.
    static EditorProperty New(Variant.Type type, string name, PropertyHint hint, string hintString) {
      return EditorInspector.InstantiatePropertyEditor(null, type, name, hint, hintString, (uint)PropertyUsageFlags.Editor);
    }

    void AddText(string text) {
      AddCustomControl(new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, ThemeTypeVariation = "HeaderSmall" });
    }

    static void AddButton(HBoxContainer row, string text, string tooltip, QuantumAsset asset,
      Func<List<AIConfig.KeyValuePair>, List<AIConfig.KeyValuePair>, List<AIConfig.KeyValuePair>> change) {
      var button = new Button { Text = text, TooltipText = tooltip, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
      button.Pressed += () => {
        if (asset.Object is not AIConfig config) {
          return;
        }
        if (BotDocumentFiles.LoadAsset(config.DefaultConfig.Id.Value)?.Object is not AIConfig source) {
          EditorInterface.Singleton.GetEditorToaster().PushToast("Pick a default config first.", EditorToaster.Severity.Warning);
          return;
        }
        SetValues(asset, text, change(config.KeyValuePairs, source.KeyValuePairs));
      };
      row.AddChild(button);
    }

    /// <summary>Replaces the values of a config in one undo step.</summary>
    static void SetValues(QuantumAsset asset, string action, List<AIConfig.KeyValuePair> values) {
      var (before, after) = (State((AIConfig)asset.Object), State(new AIConfig { KeyValuePairs = values }));
      if (GD.VarToStr(before) == GD.VarToStr(after)) {
        EditorInterface.Singleton.GetEditorToaster().PushToast("The config has these values already.");
        return;
      }
      var undo = EditorInterface.Singleton.GetEditorUndoRedo();
      undo.CreateAction(action, UndoRedo.MergeMode.Disable, asset);
      foreach (var (name, value) in after) {
        undo.AddDoProperty(asset, name.AsStringName(), value);
      }
      foreach (var (name, value) in before) {
        undo.AddUndoProperty(asset, name.AsStringName(), value);
      }
      undo.AddDoMethod(asset, GodotObject.MethodName.NotifyPropertyListChanged);
      undo.AddUndoMethod(asset, GodotObject.MethodName.NotifyPropertyListChanged);
      undo.CommitAction();
    }

    /// <summary>The properties of all values. The number of them comes first.</summary>
    static GDictionary State(AIConfig config) {
      var state = new GDictionary();
      var properties = new Godot.Collections.Array<GDictionary>();
      AssetPropertyCodec.AppendProperties(config, "", properties);
      foreach (var name in properties.Select(p => p["name"].AsString()).Where(n => n.StartsWith(Pairs + "/", StringComparison.Ordinal))) {
        if (AssetPropertyCodec.TryGet(config, name, out var value)) {
          state[name] = value;
        }
      }
      return state;
    }
  }
}
#endif
