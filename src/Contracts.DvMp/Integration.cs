using System;
using System.Collections.Generic;
using Contracts.Mod.Kiosk;
using DvMp.Api;
using UnityEngine;
using UnityModManagerNet;

namespace Contracts.DvMp
{
    /// <summary>
    /// The kiosk's messages over the Multiplayer Rewrite (DvMp), as Contracts.Multiplayer does
    /// them over Multiplayer (Contracts.Mod Kiosk/DeskNet has what they mean, Contracts.Core
    /// DeskWire their form). One channel carries them all: a kind byte, then the bytes. On the
    /// host, a player's messages go to <see cref="DeskNet.OnHostMessage"/> (the player is its
    /// DvMp ID, boxed) and the host's answers to that player; on a game that joined, the host's
    /// go to <see cref="DeskNet.OnClientMessage"/>. The host's own player is not a player who
    /// joined: its kiosk runs the contracts itself.
    /// </summary>
    public static class Integration
    {
        private const string Channel = "contracts.desk";

        private static UnityModManager.ModEntry mod;
        private static Ticker ticker;

        /// <summary>Called by Contracts.dll once, at load, when DvMp runs.</summary>
        public static void Start(UnityModManager.ModEntry modEntry)
        {
            mod = modEntry;
            // A guest's world loads before its session starts; at that load it runs no contracts.
            DeskNet.LoadingToJoin = () => DvMpApi.IsJoining;
            DvMpApi.RegisterHostHandler(Channel, OnHostMessage);
            DvMpApi.RegisterHandler(Channel, OnClientMessage);
            DvMpApi.SessionStarted += OnSessionStarted;
            DvMpApi.SessionEnded += OnSessionEnded;
            DvMpApi.PlayerLeft += OnPlayerLeft;
            mod.Logger.Log($"multiplayer: its DvMp part is loaded (DvMp API {DvMpApi.Version})");
        }

        private static void OnSessionStarted()
        {
            try
            {
                DeskNet.OnSessionEnded();
                if (DvMpApi.IsHost)
                {
                    DeskNet.SendToPlayer = (player, kind, data) =>
                    {
                        if (DvMpApi.IsHost && player is byte to)
                            DvMpApi.SendToPlayer(to, Channel, Frame(kind, data));
                    };
                    DeskNet.CarsWithPlayers = CarsWithPlayers;
                    // One wallet for the session: what a guest pays at its kiosk's register reaches this game's cash.
                    DeskNet.SharedWallet = true;
                    mod.Logger.Log("multiplayer: hosting: the players' kiosks are served from here");
                }
                else
                {
                    DeskNet.AddOnProblem = null;
                    DeskNet.SendToHost = (kind, data) => DvMpApi.SendToHost(Channel, Frame(kind, data));
                    DeskNet.OnJoined();
                }
                EnsureTicker();
            }
            catch (Exception e)
            {
                if (DvMpApi.IsGuest)
                    DeskNet.AddOnProblem = "its multiplayer part failed to join the host";
                mod.Logger.LogException("multiplayer: the session's start failed on this side; players who join get no Contracts menu", e);
            }
        }

        private static void OnSessionEnded() => DeskNet.OnSessionEnded();

        private static void OnPlayerLeft(byte player) => DeskNet.OnPlayerLeft(player);

        private static void OnHostMessage(byte player, byte[] payload)
        {
            if (payload == null || payload.Length < 1)
                return;
            // The host's own kiosk is the desk itself; a message from it is not a player's.
            object from = player == DvMpApi.HostPlayerId ? null : (object)player;
            DeskNet.OnHostMessage(from, NameOf(player), payload[0], Body(payload));
        }

        private static void OnClientMessage(byte player, byte[] payload)
        {
            if (!DvMpApi.IsGuest || player != DvMpApi.HostPlayerId || payload == null || payload.Length < 1)
                return;
            DeskNet.OnClientMessage(payload[0], Body(payload));
        }

        private static string NameOf(byte player)
        {
            foreach (var p in DvMpApi.Players)
            {
                if (p.Id == player)
                    return p.Name ?? "a player";
            }
            return "a player";
        }

        /// <summary>The cars the session's players are on; null (sales blocked) if a player's place is unknown here.</summary>
        private static IEnumerable<TrainCar> CarsWithPlayers()
        {
            var cars = new List<TrainCar>();
            foreach (var p in DvMpApi.Players)
            {
                if (!DvMpApi.TryGetPlace(p.Id, out _, out var car))
                    return null;
                if (car != null)
                    cars.Add(car);
            }
            return cars;
        }

        private static byte[] Frame(byte kind, byte[] data)
        {
            var bytes = new byte[1 + (data?.Length ?? 0)];
            bytes[0] = kind;
            data?.CopyTo(bytes, 1);
            return bytes;
        }

        private static byte[] Body(byte[] payload)
        {
            var data = new byte[payload.Length - 1];
            Array.Copy(payload, 1, data, 0, data.Length);
            return data;
        }

        private static void EnsureTicker()
        {
            if (ticker != null)
                return;
            var go = new GameObject("[contracts dvmp]");
            UnityEngine.Object.DontDestroyOnLoad(go);
            ticker = go.AddComponent<Ticker>();
        }

        /// <summary>Keeps the kiosks up to date: DeskNet.Tick every two seconds, in a session.</summary>
        private sealed class Ticker : MonoBehaviour
        {
            private float timer;

            private void Update()
            {
                if (!DvMpApi.InSession)
                    return;
                timer -= Time.unscaledDeltaTime;
                if (timer > 0f)
                    return;
                timer = 2f;
                DeskNet.Tick(2f);
            }
        }
    }
}
