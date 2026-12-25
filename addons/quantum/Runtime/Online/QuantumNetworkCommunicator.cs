namespace Quantum {
  using System;
  using System.Collections.Generic;
  using Photon.Client;
  using Photon.Deterministic;
  using Photon.Realtime;

  /// <summary>
  /// This class implements the Quantum interface <see cref="ICommunicator"/> and uses Photon Realtime
  /// to support sending <see cref="RaiseEvent(byte, byte[], int, bool, int[])"/> and receiving <see cref="AddEventListener(Photon.Deterministic.OnEventReceived)"/> 
  /// network messages from the Photon Cloud.
  /// </summary>
  public partial class QuantumNetworkCommunicator : ICommunicator {
    private readonly RealtimeClient _realtimeClient;
    private readonly Dictionary<Byte, Object> _parameters;
    readonly ByteArraySlice _sendSlice = new ByteArraySlice();
    private RaiseEventArgs _eventOptions;
    private Action<EventData> _lastEventCallback;

    /// <summary>
    /// When this class is assigned to a Quantum session this option configures what happens to the standing 
    /// online connecting when the Quantum simulation is completed. By default the connection is shutdown as well.
    /// Other options are staying in the Photon room or returning to the master server.
    /// </summary>
    public ShutdownConnectionOptions ShutdownConnectionOptions { get; set; }

    /// <summary>
    /// The Realtime client object which is assigned inside the constructor.
    /// </summary>
    public RealtimeClient NetworkClient => _realtimeClient;

    /// <summary>
    /// Returns <see cref="RealtimeClient.IsConnected"/>.
    /// </summary>
    public Boolean IsConnected {
      get {
        return _realtimeClient.IsConnected;
      }
    }

    /// <summary>
    /// Returns the RTT measured by the Realtime client.
    /// </summary>
    public Int32 RoundTripTime {
      get {
        return (int)_realtimeClient.RealtimePeer.Stats.RoundtripTime;
      }
    }

    /// <summary>
    /// Returns the Photon Actor Number that this client was assigned to.
    /// </summary>
    public Int32 ActorNumber => _realtimeClient.LocalPlayer.ActorNumber;

    /// <summary>
    /// Create instance to assign to <see cref="SessionRunner.Arguments.Communicator"/>.
    /// The client object is expected to be connected to a game server (joined a room).
    /// </summary>
    /// <param name="loadBalancingClient">The connected Realtime client object</param>
    /// <param name="shutdownConnectionOptions">Optionally chose the shutdown behaviour</param>
    public QuantumNetworkCommunicator(RealtimeClient loadBalancingClient, ShutdownConnectionOptions shutdownConnectionOptions = ShutdownConnectionOptions.Disconnect) {
      _realtimeClient = loadBalancingClient;
      _realtimeClient.RealtimePeer.PingInterval = 50;
      _realtimeClient.RealtimePeer.UseByteArraySlicePoolForEvents = true;

      _parameters = new Dictionary<Byte, Object>();
      _parameters[ParameterCode.ReceiverGroup] = (byte)ReceiverGroup.All;

      _eventOptions = new RaiseEventArgs();
      ShutdownConnectionOptions = shutdownConnectionOptions;
    }

    /// <summary>
    /// Called by Quantum to recycle incoming message objects.
    /// </summary>
    /// <param name="obj">Message object to recycle</param>
    public void DisposeEventObject(object obj) {
      if (obj is ByteArraySlice bas) {
        bas.Release();
      }
    }

    /// <summary>
    /// Called by Quantum to send messages.
    /// </summary>
    public void RaiseEvent(Byte eventCode, byte[] message, int messageLength, Boolean reliable, Int32[] toPlayers) {
      _sendSlice.Buffer = message;
      _sendSlice.Count = messageLength;
      _sendSlice.Offset = 0;

      _eventOptions.TargetActors = toPlayers;

      var sendOptions = new SendOptions {
        // Send all unreliable messages via channel 1
        Channel = reliable ? (byte)0 : (byte)1,
        // Send all unreliable messages as Unsequenced
        DeliveryMode = reliable ? DeliveryMode.Reliable : DeliveryMode.UnreliableUnsequenced
      };

      _realtimeClient.OpRaiseEvent(eventCode, _sendSlice, _eventOptions, sendOptions);

      // If multiple events are send during a "frame" this only has to be called once after raising them.
      _realtimeClient.RealtimePeer.SendOutgoingCommands();
    }

    /// <summary>
    /// Called by Quantum to subscribe to incoming messages.
    /// </summary>
    public void AddEventListener(OnEventReceived onEventReceived) {
      RemoveEventListener();

      // save callback we know how to de-register it
      _lastEventCallback = (eventData) => {
        var bas = eventData.CustomData as ByteArraySlice;
        if (bas != null) {
          onEventReceived(eventData.Code, bas.Buffer, bas.Count, bas);
        }
      };

      _realtimeClient.EventReceived += _lastEventCallback;
    }

    /// <summary>
    /// Called by Quantum to update the Realtime client.
    /// </summary>
    public void Service() {
      // Can be optimized by splitting into receiving and sending and called from Quantum accordingly
      _realtimeClient.Service();
    }

    /// <summary>
    /// Called by Quantum when the simulation is shut down.
    /// Also called by the <see cref="SessionRunner"/> when shutting down.
    /// </summary>
    public void OnDestroy() {
      RemoveEventListener();
      EndConnection(ShutdownConnectionOptions);
    }

    /// <summary>
    /// Called when the <see cref="SessionRunner"/> is shutting down async.
    /// </summary>
    public System.Threading.Tasks.Task OnDestroyAsync() {
      RemoveEventListener();
      return EndConnectionAsync(ShutdownConnectionOptions);
    }

    private void RemoveEventListener() {
      if (_lastEventCallback != null) {
        _realtimeClient.EventReceived -= _lastEventCallback;
        _lastEventCallback = null;
      }
    }

    private void EndConnection(ShutdownConnectionOptions option) {
      switch (option) {
        case ShutdownConnectionOptions.None:
          return;
        case ShutdownConnectionOptions.LeaveRoom:
        case ShutdownConnectionOptions.LeaveRoomAndBecomeInactive:
          if (_realtimeClient.State == ClientState.Joined) {
            _realtimeClient.OpLeaveRoom(option == ShutdownConnectionOptions.LeaveRoomAndBecomeInactive);
            return;
          }

          break;
      }

      _realtimeClient.Disconnect();
    }

    private System.Threading.Tasks.Task EndConnectionAsync(ShutdownConnectionOptions option) {
      switch (option) {
        case ShutdownConnectionOptions.None:
          return System.Threading.Tasks.Task.CompletedTask;
        case ShutdownConnectionOptions.LeaveRoom:
        case ShutdownConnectionOptions.LeaveRoomAndBecomeInactive:
          if (_realtimeClient.State == ClientState.Joined) {
            return _realtimeClient.LeaveRoomAsync(option == ShutdownConnectionOptions.LeaveRoomAndBecomeInactive);
          }

          if (_realtimeClient.State == ClientState.Leaving || 
              _realtimeClient.State == ClientState.DisconnectingFromGameServer ||
              _realtimeClient.State == ClientState.ConnectedToMasterServer) {
            // Already leaving the room, wait for the result.
            // This is also a workaround for the session runner async shutdown where inside internal destruction protocols this method was already called.
            var handler = _realtimeClient.CreateConnectionHandler(false);
            handler.Disposables.Enqueue(_realtimeClient.CallbackMessage.ListenManual<OnDisconnectedMsg>(m => handler.SetException(new DisconnectException(m.cause))));
            handler.Disposables.Enqueue(_realtimeClient.CallbackMessage.ListenManual<OnConnectedToMasterMsg>(m => handler.SetResult(Photon.Realtime.ErrorCode.Ok)));
            return handler.Task;
          }

          break;
      }

      return _realtimeClient.DisconnectAsync();
    }
  }
}
