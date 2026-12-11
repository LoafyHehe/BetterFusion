using BetterFusion.Core;
using BetterFusion.Security;
using BetterFusion.UI;
using Il2CppSLZ.Bonelab;
using Il2CppTMPro;
using LabFusion.Marrow.Proxies;
using LabFusion.Menu;
using LabFusion.Network;
using LabFusion.Utilities;
using UnityEngine;
using UnityEngine.UI;

namespace BetterFusion.Social;

public static class FriendsTabIntegrator
{
    private const string FriendsPageName = "page_Friends";
    private const string FriendsToolbarButtonName = "button_Friends";

    private static MenuPage? _friendsPage;
    private static int _friendsSubPageIndex = -1;
    private static PageElement? _listPage;
    private static PageElement? _detailRootPage;

    private static string _selectedPeerId = string.Empty;
    private static string _selectedPeerName = string.Empty;
    private static string _draftMessage = string.Empty;
    private static RawImage? _faceTimePreviewImage;
    private static GameObject? _stringTemplate;
    private static bool _dirtyUi;
    private static bool _initialized;

    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        FusionMenuDiscovery.OnMenuSpawnedEvent += OnMenuSpawned;
        FusionMenuDiscovery.OnToolbarPopulatedEvent += OnToolbarPopulated;
        FriendsStorage.OnFriendsChanged += MarkDirty;
        FriendsStorage.OnChatUpdated += (_) => MarkDirty();
        SocialNetworkTransport.OnPresenceUpdated += MarkDirty;
        VoiceAndFaceTimeController.OnCallStateChanged += MarkDirty;
        VoiceAndFaceTimeController.OnRemoteVideoUpdated += OnRemoteVideoUpdated;
    }

    public static void Tick()
    {
        if (_dirtyUi && _friendsPage != null && _friendsPage.gameObject.activeInHierarchy)
        {
            _dirtyUi = false;
            RebuildFriendsList();
            RebuildDetailPanel();
        }
    }

    private static void MarkDirty() => _dirtyUi = true;

    private static void OnRemoteVideoUpdated(Texture2D tex)
    {
        if (_faceTimePreviewImage != null)
        {
            _faceTimePreviewImage.texture = tex;
            _faceTimePreviewImage.gameObject.SetActive(true);
        }
    }

    private static void OnMenuSpawned(GameObject menuRoot)
    {
        if (!BetterFusionConfig.Instance.EnableSocialSuite)
        {
            return;
        }

        try
        {
            CreateFriendsPage(menuRoot);
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"FriendsTabIntegrator page setup warning: {ex.Message}");
        }
    }

    private static void OnToolbarPopulated(GameObject toolbarObj)
    {
        if (!BetterFusionConfig.Instance.EnableSocialSuite)
        {
            return;
        }

        try
        {
            CreateToolbarButton(toolbarObj);
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"FriendsTabIntegrator toolbar setup warning: {ex.Message}");
        }
    }

    private static void CreateFriendsPage(GameObject menuRoot)
    {
        if (menuRoot.transform.Find(FriendsPageName) != null)
        {
            return;
        }

        var rootPage = MenuPageHelper.RootPage;
        var settingsTemplate = menuRoot.transform.Find("page_Settings");
        if (rootPage == null || settingsTemplate == null)
        {
            return;
        }

        var cloned = GameObject.Instantiate(settingsTemplate.gameObject, menuRoot.transform, false);
        cloned.name = FriendsPageName;
        cloned.SetActive(false);

        _friendsPage = cloned.GetComponent<MenuPage>();
        if (_friendsPage == null)
        {
            return;
        }

        // Register in Fusion's native MenuPage SubPages hierarchy cleanly
        _friendsPage.Parent = rootPage;
        if (!rootPage.SubPages.Contains(_friendsPage))
        {
            rootPage.SubPages.Add(_friendsPage);
        }
        _friendsSubPageIndex = rootPage.SubPages.IndexOf(_friendsPage);

        // Update cloned SETTINGS header label to FRIENDS
        var headers = cloned.GetComponentsInChildren<TMP_Text>(true);
        foreach (var header in headers)
        {
            if (header != null && string.Equals(header.text?.Trim(), "SETTINGS", StringComparison.OrdinalIgnoreCase))
            {
                header.text = "FRIENDS";
            }
        }

        // Locate left categories list & right detail panel from the cloned page_Settings structure
        var catContent = cloned.transform.Find("scrollRect_Categories/Viewport/Content")?.GetComponent<PageElement>();
        var optContent = cloned.transform.Find("scrollRect_Options/Viewport/Content")?.GetComponent<PageElement>();
        if (catContent == null || optContent == null)
        {
            return;
        }

        _listPage = catContent.AddPage("Friends");
        _detailRootPage = optContent.AddPage("Details");

        var searchBar = menuRoot.transform.Find("page_Matchmaking/page_Browser/page_Search/group_Search/button_SearchBar")
                        ?? menuRoot.transform.Find("page_Matchmaking/page_Code/grid_Buttons/button_Code");
        if (searchBar != null)
        {
            _stringTemplate = searchBar.gameObject;
        }

        _friendsPage.OnShown += () =>
        {
            SocialNetworkTransport.BroadcastLocalPresenceNow();
            RebuildFriendsList();
            RebuildDetailPanel();
            ThemeEngine.ApplyCurrentTheme(cloned);
        };

        ButtonCornerRoundingPatch.ApplyToHierarchy(cloned);
        ThemeEngine.ApplyCurrentTheme(cloned);
    }

    private static void CreateToolbarButton(GameObject toolbarObj)
    {
        if (toolbarObj.transform.Find(FriendsToolbarButtonName) != null)
        {
            return;
        }

        var templateTr = toolbarObj.transform.Find("button_Profile")
                         ?? toolbarObj.transform.Find("button_Notifications");
        if (templateTr == null)
        {
            return;
        }

        var btnGo = GameObject.Instantiate(templateTr.gameObject, toolbarObj.transform, false);
        btnGo.name = FriendsToolbarButtonName;
        btnGo.SetActive(true);

        // Place neatly beside Profile/Notifications before right-edge controls
        int targetIdx = Math.Max(1, toolbarObj.transform.childCount - 2);
        btnGo.transform.SetSiblingIndex(targetIdx);

        var button = btnGo.GetComponent<Button>();
        if (button != null)
        {
            button.onClick = new Button.ButtonClickedEvent();
            button.AddClickEvent(OpenFriendsPage);
        }

        // Apply subtle visual tint distinguishing Friends while honoring Fusion icon style
        var raw = btnGo.GetComponentInChildren<RawImage>(true);
        if (raw != null)
        {
            raw.color = new Color(0.75f, 0.92f, 1f, 1f);
        }

        // Re-ensure VR tactile/audio feedback on the new toolbar button
        if (UIRig.Instance != null)
        {
            var feedbackRoot = UIRig.Instance.transform.Find("DATAMANAGER/CONTROL_FEEDBACK");
            if (feedbackRoot != null && button != null && btnGo.GetComponent<ButtonHoverClick>() == null)
            {
                MenuButtonHelper.PopulateButton(
                    button,
                    feedbackRoot.GetComponent<Feedback_Tactile>(),
                    feedbackRoot.GetComponent<Feedback_Audio>());
            }
        }

        NavBarDockController.ApplyCurrentDock();
    }

    public static void OpenFriendsPage()
    {
        var rootPage = MenuPageHelper.RootPage;
        if (rootPage == null || _friendsPage == null)
        {
            return;
        }

        rootPage.SelectSubPage(_friendsPage);
    }

    private static void RebuildFriendsList()
    {
        if (_listPage == null)
        {
            return;
        }

        _listPage.RemoveElements();

        var friends = FriendsStorage.GetFriendsSnapshot();
        var livePeers = SocialNetworkTransport.GetLivePeersSnapshot();
        var liveById = livePeers.ToDictionary(p => p.PlatformId, p => p, StringComparer.Ordinal);

        var friendsHeader = _listPage.AddElement<FunctionElement>($"Friends ({friends.Count})");
        if (friendsHeader != null)
        {
            friendsHeader.WithInteractability(false).WithColor(new Color(0.75f, 0.9f, 1f, 1f));
        }

        if (friends.Count == 0)
        {
            var emptyItem = _listPage.AddElement<FunctionElement>("No saved friends yet");
            emptyItem?.WithInteractability(false);
        }
        else
        {
            foreach (var f in friends)
            {
                bool onlineHere = liveById.ContainsKey(f.PlatformId);
                string tag = onlineHere ? "[In Lobby]" : (string.IsNullOrEmpty(f.LastKnownLobbyCode) ? "[Offline]" : $"[{f.LastKnownLobbyCode}]");
                string label = $"{f.DisplayName} {tag}";

                var entry = _listPage.AddElement<FunctionElement>(label);
                if (entry != null)
                {
                    entry.WithColor(onlineHere ? new Color(0.65f, 1f, 0.72f, 1f) : Color.white)
                        .Do(() =>
                        {
                            _selectedPeerId = f.PlatformId;
                            _selectedPeerName = f.DisplayName;
                            RebuildDetailPanel();
                        });
                }
            }
        }

        var lobbyHeader = _listPage.AddElement<FunctionElement>($"In Lobby ({livePeers.Count})");
        if (lobbyHeader != null)
        {
            lobbyHeader.WithInteractability(false).WithColor(new Color(0.75f, 0.9f, 1f, 1f));
        }

        if (livePeers.Count == 0)
        {
            var noneItem = _listPage.AddElement<FunctionElement>("No other BetterFusion peers");
            noneItem?.WithInteractability(false);
        }
        else
        {
            foreach (var peer in livePeers)
            {
                bool isFriend = FriendsStorage.IsFriend(peer.PlatformId);
                string title = isFriend ? $"{peer.DisplayName} *" : $"+ Add {peer.DisplayName}";

                var item = _listPage.AddElement<FunctionElement>(title);
                if (item != null)
                {
                    item.WithColor(new Color(0.8f, 0.9f, 1f, 1f))
                        .Do(() =>
                        {
                            if (!FriendsStorage.IsFriend(peer.PlatformId))
                            {
                                FriendsStorage.AddOrUpdateFriend(peer.PlatformId, peer.DisplayName, peer.LobbyCode, peer.LobbyId);
                            }

                            _selectedPeerId = peer.PlatformId;
                            _selectedPeerName = peer.DisplayName;
                            RebuildFriendsList();
                            RebuildDetailPanel();
                        });
                }
            }
        }

        if (_friendsPage != null)
        {
            ButtonCornerRoundingPatch.ApplyToHierarchy(_friendsPage.gameObject);
            ThemeEngine.ApplyCurrentTheme(_friendsPage.gameObject);
        }
    }

    private static void RebuildDetailPanel()
    {
        if (_detailRootPage == null)
        {
            return;
        }

        _detailRootPage.RemoveElements();
        _faceTimePreviewImage = null;

        // Active Call Banner if ringing or connected
        if (VoiceAndFaceTimeController.CallState != SocialCallState.Idle)
        {
            var callGroup = _detailRootPage.AddElement<GroupElement>(
                $"Call: {VoiceAndFaceTimeController.CallState} ({VoiceAndFaceTimeController.ActivePeerName})");

            if (VoiceAndFaceTimeController.CallState == SocialCallState.IncomingRinging)
            {
                callGroup.AddElement<FunctionElement>("Accept Call")
                    .WithColor(Color.green)
                    .Do(() =>
                    {
                        VoiceAndFaceTimeController.AcceptIncomingCall();
                        RebuildDetailPanel();
                    });
                callGroup.AddElement<FunctionElement>("Decline Call")
                    .WithColor(Color.red)
                    .Do(() =>
                    {
                        VoiceAndFaceTimeController.DeclineIncomingCall();
                        RebuildDetailPanel();
                    });
            }
            else
            {
                callGroup.AddElement<FunctionElement>(
                        VoiceAndFaceTimeController.LocalMuted ? "Unmute Mic" : "Mute Mic")
                    .Do(() =>
                    {
                        VoiceAndFaceTimeController.LocalMuted = !VoiceAndFaceTimeController.LocalMuted;
                        RebuildDetailPanel();
                    });

                if (BetterFusionConfig.Instance.EnableFaceTimeVideo)
                {
                    callGroup.AddElement<FunctionElement>(
                            VoiceAndFaceTimeController.LocalVideoEnabled ? "FaceTime Video: ON" : "FaceTime Video: OFF")
                        .Do(() =>
                        {
                            VoiceAndFaceTimeController.ToggleVideo();
                            RebuildDetailPanel();
                        });
                }

                callGroup.AddElement<FunctionElement>("Hang Up")
                    .WithColor(Color.red)
                    .Do(() =>
                    {
                        VoiceAndFaceTimeController.HangUp();
                        RebuildDetailPanel();
                    });

                AttachFaceTimePreview(callGroup.transform);
            }
        }

        if (string.IsNullOrEmpty(_selectedPeerId))
        {
            var emptyGroup = _detailRootPage.AddElement<GroupElement>("Select a Friend or Lobby Player");
            emptyGroup.AddElement<LabelElement>("Pick someone on the left to chat, join, or call.");
            return;
        }

        var friend = FriendsStorage.GetFriend(_selectedPeerId);
        string name = friend?.DisplayName ?? _selectedPeerName;

        // Profile & Actions
        var actionsGroup = _detailRootPage.AddElement<GroupElement>(name);
        string lobbyCode = friend?.LastKnownLobbyCode ?? string.Empty;

        if (!string.IsNullOrEmpty(lobbyCode))
        {
            actionsGroup.AddElement<FunctionElement>($"Join Lobby ({lobbyCode})")
                .WithColor(Color.green)
                .Do(() => ConnectionStabilityMonitor.TryJoinLobbyByCode(lobbyCode));
        }

        if (NetworkInfo.HasServer)
        {
            actionsGroup.AddElement<FunctionElement>("Send Lobby Invite")
                .Do(() => SocialNetworkTransport.SendLobbyInvite(_selectedPeerId));
        }

        if (BetterFusionConfig.Instance.EnableVoiceCalls && VoiceAndFaceTimeController.CallState == SocialCallState.Idle)
        {
            actionsGroup.AddElement<FunctionElement>("Start Voice / FaceTime Call")
                .WithColor(Color.cyan)
                .Do(() =>
                {
                    VoiceAndFaceTimeController.StartOutgoingCall(_selectedPeerId, name);
                    RebuildDetailPanel();
                });
        }

        if (friend != null)
        {
            actionsGroup.AddElement<FunctionElement>("Remove Friend")
                .WithColor(new Color(1f, 0.6f, 0.6f, 1f))
                .Do(() =>
                {
                    FriendsStorage.RemoveFriend(_selectedPeerId);
                    _selectedPeerId = string.Empty;
                    RebuildFriendsList();
                    RebuildDetailPanel();
                });
        }
        else
        {
            actionsGroup.AddElement<FunctionElement>("Save as Friend")
                .WithColor(Color.green)
                .Do(() =>
                {
                    FriendsStorage.AddOrUpdateFriend(_selectedPeerId, name, NetworkHelper.GetServerCode(), NetworkHelper.GetSeverID());
                    RebuildFriendsList();
                    RebuildDetailPanel();
                });
        }

        // Chat Input & Quick Replies
        var composerGroup = _detailRootPage.AddElement<GroupElement>("Chat");
        StringElement? inputEl = composerGroup.AddElement<StringElement>("Message");
        if (inputEl == null && _stringTemplate != null)
        {
            var clonedInput = GameObject.Instantiate(_stringTemplate, composerGroup.transform, false);
            clonedInput.name = "button_ChatInput";
            clonedInput.SetActive(true);
            inputEl = clonedInput.GetComponent<StringElement>();
        }

        if (inputEl != null)
        {
            inputEl.Title = "Message";
            inputEl.EmptyFormat = "Type message...";
            inputEl.Value = _draftMessage;
            inputEl.OnValueChanged += (val) => _draftMessage = val ?? string.Empty;
            inputEl.OnSubmitted += () =>
            {
                if (!string.IsNullOrWhiteSpace(_draftMessage))
                {
                    SocialNetworkTransport.SendChatText(_selectedPeerId, _draftMessage);
                    _draftMessage = string.Empty;
                    RebuildDetailPanel();
                }
            };
        }

        composerGroup.AddElement<FunctionElement>("Send Message")
            .Do(() =>
            {
                if (!string.IsNullOrWhiteSpace(_draftMessage))
                {
                    SocialNetworkTransport.SendChatText(_selectedPeerId, _draftMessage);
                    _draftMessage = string.Empty;
                    RebuildDetailPanel();
                }
            });

        composerGroup.AddElement<FunctionElement>("Quick: Join my lobby!")
            .Do(() =>
            {
                SocialNetworkTransport.SendChatText(_selectedPeerId, "Join my lobby!");
                RebuildDetailPanel();
            });

        // Message Log
        var history = FriendsStorage.GetMessages(_selectedPeerId);
        var logGroup = _detailRootPage.AddElement<GroupElement>($"Messages ({history.Count})");
        int start = Math.Max(0, history.Count - 12);
        for (int i = start; i < history.Count; i++)
        {
            var msg = history[i];
            string prefix = msg.IsOutgoing ? "You" : msg.SenderName;
            logGroup.AddElement<LabelElement>($"{prefix}: {msg.Text}");
        }

        if (_friendsPage != null)
        {
            ButtonCornerRoundingPatch.ApplyToHierarchy(_friendsPage.gameObject);
            ThemeEngine.ApplyCurrentTheme(_friendsPage.gameObject);
        }
    }

    private static void AttachFaceTimePreview(Transform parent)
    {
        try
        {
            var go = new GameObject("betterfusion_FaceTimePreview");
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.sizeDelta = new Vector2(180f, 180f);

            var raw = go.AddComponent<RawImage>();
            raw.texture = VoiceAndFaceTimeController.RemoteVideoTexture;
            raw.gameObject.SetActive(VoiceAndFaceTimeController.RemoteVideoTexture != null);
            _faceTimePreviewImage = raw;
        }
        catch
        {
            // Audio-only call still continues normally
        }
    }
}
