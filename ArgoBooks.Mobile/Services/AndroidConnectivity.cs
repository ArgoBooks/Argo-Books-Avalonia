using System;
using System.Linq;
using Android.Content;
using ArgoBooks.Mobile.UI.Platform;
using ConnectionProfile = Microsoft.Maui.Networking.ConnectionProfile;
using MauiConnectivity = Microsoft.Maui.Networking.Connectivity;
using NetworkAccess = Microsoft.Maui.Networking.NetworkAccess;

namespace ArgoBooks.Mobile.Services;

public sealed class AndroidConnectivity : IConnectivity
{
    public AndroidConnectivity()
    {
        MauiConnectivity.ConnectivityChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
    }

    public bool IsOnline => MauiConnectivity.Current.NetworkAccess == NetworkAccess.Internet;

    public ConnectionKind Kind
    {
        get
        {
            if (!IsOnline)
                return ConnectionKind.None;
            var profiles = MauiConnectivity.Current.ConnectionProfiles.ToList();
            if (profiles.Contains(ConnectionProfile.WiFi) || profiles.Contains(ConnectionProfile.Ethernet))
                return ConnectionKind.Wifi;
            return profiles.Contains(ConnectionProfile.Cellular) ? ConnectionKind.Cellular : ConnectionKind.Other;
        }
    }

    public bool IsMetered =>
        Android.App.Application.Context.GetSystemService(Context.ConnectivityService) is Android.Net.ConnectivityManager manager
        && manager.IsActiveNetworkMetered;

    public event EventHandler? Changed;
}
