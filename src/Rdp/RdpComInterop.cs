using System;
using System.Runtime.InteropServices;

namespace SilentRDP.Rdp
{
    // Verified directly from C:\Windows\System32\mstscax.dll TypeLib

    internal static class RdpClsids
    {
        public const string MsRdpClient10NotSafeForScripting = "a0c63c30-f08d-4ab4-907c-34905d770c7d";
        public const string MsRdpClient9NotSafeForScripting = "8b918b82-7985-4c24-89df-c33ad2bbfbcd";
    }

    [ComImport]
    [Guid("28904001-04b6-436c-a55b-0af1a0883dc9")]
    [InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    internal interface IMsRdpClient9
    {
        [DispId(1)] string Server { [DispId(1)] get; [DispId(1)] set; }
        [DispId(2)] string Domain { [DispId(2)] get; [DispId(2)] set; }
        [DispId(3)] string UserName { [DispId(3)] get; [DispId(3)] set; }
        [DispId(6)] short Connected { [DispId(6)] get; }
        [DispId(12)] int DesktopWidth { [DispId(12)] get; [DispId(12)] set; }
        [DispId(13)] int DesktopHeight { [DispId(13)] get; [DispId(13)] set; }
        [DispId(30)] void Connect();
        [DispId(31)] void Disconnect();
        [DispId(100)] int ColorDepth { [DispId(100)] get; [DispId(100)] set; }
        [DispId(102)] IMsRdpClientSecuredSettings SecuredSettings2 { [DispId(102)] get; }
        [DispId(104)] bool FullScreen { [DispId(104)] get; [DispId(104)] set; }
        [DispId(503)] string GetErrorDescription(uint disconnectReason, uint extendedDisconnectReason);
        [DispId(701)] IMsRdpClientAdvancedSettings8 AdvancedSettings9 { [DispId(701)] get; }
        [DispId(801)] void SyncSessionDisplaySettings();
        [DispId(802)] void UpdateSessionDisplaySettings(
            uint ulDesktopWidth,
            uint ulDesktopHeight,
            uint ulPhysicalWidth,
            uint ulPhysicalHeight,
            uint ulOrientation,
            uint ulDesktopScaleFactor,
            uint ulDeviceScaleFactor);
    }

    [ComImport]
    [Guid("605befcf-39c1-45cc-a811-068fb7be346d")]
    [InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    internal interface IMsRdpClientSecuredSettings
    {
        [DispId(3)] int FullScreen { [DispId(3)] get; [DispId(3)] set; }
        [DispId(4)] int KeyboardHookMode { [DispId(4)] get; [DispId(4)] set; }
        [DispId(5)] int AudioRedirectionMode { [DispId(5)] get; [DispId(5)] set; }
    }

    [ComImport]
    [Guid("89acb528-2557-4d16-8625-226a30e97e9a")]
    [InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    internal interface IMsRdpClientAdvancedSettings8
    {
        [DispId(17)] bool EnableCredSspSupport { [DispId(17)] get; [DispId(17)] set; }
        [DispId(108)] int RDPPort { [DispId(108)] get; [DispId(108)] set; }
        [DispId(184)] bool SmartSizing { [DispId(184)] get; [DispId(184)] set; }
        [DispId(186)] string ClearTextPassword { [DispId(186)] set; }
        [DispId(187)] bool DisplayConnectionBar { [DispId(187)] get; [DispId(187)] set; }
        [DispId(189)] bool GrabFocusOnConnect { [DispId(189)] get; [DispId(189)] set; }
        [DispId(191)] bool RedirectDrives { [DispId(191)] get; [DispId(191)] set; }
        [DispId(192)] bool RedirectPrinters { [DispId(192)] get; [DispId(192)] set; }
        [DispId(193)] bool RedirectPorts { [DispId(193)] get; [DispId(193)] set; }
        [DispId(194)] bool RedirectSmartCards { [DispId(194)] get; [DispId(194)] set; }
        [DispId(206)] bool EnableAutoReconnect { [DispId(206)] get; [DispId(206)] set; }
        [DispId(207)] int MaxReconnectAttempts { [DispId(207)] get; [DispId(207)] set; }
        [DispId(212)] uint AuthenticationLevel { [DispId(212)] get; [DispId(212)] set; }
        [DispId(213)] bool RedirectClipboard { [DispId(213)] get; [DispId(213)] set; }
        [DispId(215)] uint AudioRedirectionMode { [DispId(215)] get; [DispId(215)] set; }
        [DispId(218)] bool RedirectDevices { [DispId(218)] get; [DispId(218)] set; }
        [DispId(219)] bool RedirectPOSDevices { [DispId(219)] get; [DispId(219)] set; }
        [DispId(228)] bool AudioCaptureRedirectionMode { [DispId(228)] get; [DispId(228)] set; }
        [DispId(232)] bool NegotiateSecurityLayer { [DispId(232)] get; [DispId(232)] set; }
        [DispId(234)] bool RedirectDirectX { [DispId(234)] get; [DispId(234)] set; }
        [DispId(235)] uint NetworkConnectionType { [DispId(235)] get; [DispId(235)] set; }
    }

    // Exact vtable slot layout verified from mstscax.dll (IUnknown-based)
    [ComImport]
    [Guid("4f6996d5-d7b1-412c-b0ff-063718566907")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMsRdpClientNonScriptable5
    {
        // IMsTscNonScriptable (vft 24..96)
        void put_ClearTextPassword([MarshalAs(UnmanagedType.BStr)] string newVal);
        void put_PortablePassword([MarshalAs(UnmanagedType.BStr)] string newVal);
        [return: MarshalAs(UnmanagedType.BStr)] string get_PortablePassword();
        void put_PortableSalt([MarshalAs(UnmanagedType.BStr)] string newVal);
        [return: MarshalAs(UnmanagedType.BStr)] string get_PortableSalt();
        void put_BinaryPassword([MarshalAs(UnmanagedType.BStr)] string newVal);
        [return: MarshalAs(UnmanagedType.BStr)] string get_BinaryPassword();
        void put_BinarySalt([MarshalAs(UnmanagedType.BStr)] string newVal);
        [return: MarshalAs(UnmanagedType.BStr)] string get_BinarySalt();
        void ResetPassword();

        // IMsRdpClientNonScriptable (vft 104..112)
        void NotifyRedirectDeviceChange(UIntPtr wParam, IntPtr lParam);
        void SendKeys(int numKeys, [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex=0)] short[] pbArrayKeyUp,
            [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex=0)] int[] plKeyData);

        // IMsRdpClientNonScriptable2 (vft 120..128)
        void put_UIParentWindowHandle(IntPtr phwndUIParentWindowHandle);
        IntPtr get_UIParentWindowHandle();

        // IMsRdpClientNonScriptable3 (vft 136..288)
        void put_ShowRedirectionWarningDialog([MarshalAs(UnmanagedType.VariantBool)] bool pfShowRdpDrivesPage);
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_ShowRedirectionWarningDialog();
        void put_PromptForCredentials([MarshalAs(UnmanagedType.VariantBool)] bool pfPrompt);
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_PromptForCredentials();
        void put_NegotiateSecurityLayer([MarshalAs(UnmanagedType.VariantBool)] bool pfNegotiate);
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_NegotiateSecurityLayer();
        void put_EnableCredSspSupport([MarshalAs(UnmanagedType.VariantBool)] bool pfEnableSupport);
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_EnableCredSspSupport();
        void put_RedirectDynamicDrives([MarshalAs(UnmanagedType.VariantBool)] bool pfRedirectDynamicDrives);
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_RedirectDynamicDrives();
        void put_RedirectDynamicDevices([MarshalAs(UnmanagedType.VariantBool)] bool pfRedirectDynamicDevices);
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_RedirectDynamicDevices();
        IntPtr get_DeviceCollection();
        IntPtr get_DriveCollection();
        void put_WarnAboutSendingCredentials([MarshalAs(UnmanagedType.VariantBool)] bool pfWarn);
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_WarnAboutSendingCredentials();
        void put_WarnAboutClipboardRedirection([MarshalAs(UnmanagedType.VariantBool)] bool pfWarn);
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_WarnAboutClipboardRedirection();
        void put_ConnectionBarText([MarshalAs(UnmanagedType.BStr)] string pConnectionBarText);
        [return: MarshalAs(UnmanagedType.BStr)] string get_ConnectionBarText();

        // IMsRdpClientNonScriptable4 (vft 296..416)
        void put_RedirectionWarningType(int pWrnType);
        int get_RedirectionWarningType();
        void put_MarkRdpSettingsSecure([MarshalAs(UnmanagedType.VariantBool)] bool pfRdpSecure);
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_MarkRdpSettingsSecure();
        void put_PublisherCertificateChain(ref object pVarCert);
        object get_PublisherCertificateChain();
        void put_WarnAboutPrinterRedirection([MarshalAs(UnmanagedType.VariantBool)] bool pfWarn);
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_WarnAboutPrinterRedirection();
        void put_AllowCredentialSaving([MarshalAs(UnmanagedType.VariantBool)] bool pfAllowSave);
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_AllowCredentialSaving();
        void put_PromptForCredsOnClient([MarshalAs(UnmanagedType.VariantBool)] bool pfPromptForCredsOnClient);
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_PromptForCredsOnClient();
        void put_LaunchedViaClientShellInterface([MarshalAs(UnmanagedType.VariantBool)] bool pfLaunchedViaClientShellInterface);
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_LaunchedViaClientShellInterface();
        void put_TrustedZoneSite([MarshalAs(UnmanagedType.VariantBool)] bool pfIsTrustedZoneSite);
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_TrustedZoneSite();

        // IMsRdpClientNonScriptable5 (vft 424..512)
        void put_UseMultimon([MarshalAs(UnmanagedType.VariantBool)] bool pfUseMultimon);
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_UseMultimon();
        int get_RemoteMonitorCount();
        void GetRemoteMonitorsBoundingBox(out int pLeft, out int pTop, out int pRight, out int pBottom);
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_RemoteMonitorLayoutMatchesLocal();
        void put_DisableConnectionBar([MarshalAs(UnmanagedType.VariantBool)] bool pfDisableConnectionBar);
        void put_DisableRemoteAppCapsCheck([MarshalAs(UnmanagedType.VariantBool)] bool pfDisableRemoteAppCapsCheck);
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_DisableRemoteAppCapsCheck();
        void put_WarnAboutDirectXRedirection([MarshalAs(UnmanagedType.VariantBool)] bool pfWarn);
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_WarnAboutDirectXRedirection();
        void put_AllowPromptingForCredentials([MarshalAs(UnmanagedType.VariantBool)] bool pfAllow);
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_AllowPromptingForCredentials();
    }

    [ComImport]
    [Guid("336d5562-efa8-482e-8cb3-c5c0fc7a7db6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    public interface IMsTscAxEvents
    {
        [DispId(1)] void OnConnecting();
        [DispId(2)] void OnConnected();
        [DispId(3)] void OnLoginComplete();
        [DispId(4)] void OnDisconnected(int discReason);
        [DispId(5)] void OnEnterFullScreenMode();
        [DispId(6)] void OnLeaveFullScreenMode();
        [DispId(10)] void OnFatalError(int errorCode);
        [DispId(12)] void OnRemoteDesktopSizeChange(int width, int height);
        [DispId(15)] void OnConfirmClose([MarshalAs(UnmanagedType.VariantBool)] ref bool pfAllowClose);
        [DispId(17)] void OnAutoReconnecting(int disconnectReason, int attemptCount, ref int pContinueStatus);
        [DispId(22)] void OnLogonError(int lError);
        [DispId(33)] void OnAutoReconnected();
    }
}
