using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ITKamianets.Engine.Core;
using UnityEngine;
using UnityEngine.Networking;

namespace ITKamianets.Engine.Account
{
	/// <summary>
	/// The player's account, the same one Lords uses: a Firebase user, either a guest (anonymous) or signed in with Google.
	/// Everything goes through Firebase's REST API, so it works the same on Windows, Android and iOS without the Firebase SDK.
	/// A guest can later sign in with Google and keeps the same uid, so nothing is lost. Not being signed in at all is fine:
	/// a game still plays offline.
	/// </summary>
	public static class GameAccount
	{
		const string KeyRefresh = "account.refresh";
		const string KeyUid = "account.uid";
		const string KeyName = "account.name";
		const string KeyEmail = "account.email";
		const string KeyAnonymous = "account.anonymous";

		static FirebaseConfig _config = new FirebaseConfig();

		/// <summary>
		/// The game's Firebase project. Empty until the game sets it (for example with <see cref="FirebaseConfig.Create"/>); until then
		/// <see cref="IsConfigured"/> is false, sign-in answers "not set up" and the game plays offline.
		/// </summary>
		public static FirebaseConfig Config
		{
			get => _config;
			set => _config = value ?? new FirebaseConfig();
		}

		/// <summary>True once the game has set a Firebase project.</summary>
		public static bool IsConfigured => _config.IsConfigured;

		const string NotConfigured = "Accounts are not set up for this game.";

		public static bool IsSignedIn => !string.IsNullOrEmpty(Uid);
		public static string Uid { get; private set; } = "";
		public static string DisplayName { get; private set; } = "";
		public static string Email { get; private set; } = "";
		/// <summary>True for a guest. Meaningful only while <see cref="IsSignedIn"/>.</summary>
		public static bool IsGuest { get; private set; }
		public static string LastError { get; private set; } = "";
		public static bool Busy { get; private set; }

		/// <summary>Google sign-in needs an OAuth client for this platform; until one is set the screen offers the guest only.</summary>
		public static bool GoogleAvailable
		{
			get
			{
#if UNITY_STANDALONE || UNITY_EDITOR
				return IsConfigured && !string.IsNullOrEmpty(Config.GoogleDesktopClientId);
#else
				return false;
#endif
			}
		}

		public static event Action Changed;

		static string _idToken = "";
		static string _refreshToken = "";
		static DateTime _expires = DateTime.MinValue;
		static bool _restored;
		// Bumped whenever the session is dropped (sign-out, refusal, reset). Answers that arrive for an older session are ignored.
		static int _session;
		static Task<bool> _refreshing;
		static CancellationTokenSource _signInCancel;

		// ---------------------------------------------------------------- restoring

		/// <summary>Picks up the saved session: who was signed in last time, refreshed if the network is there. Safe to call every start.</summary>
		public static async Task RestoreAsync()
		{
			if (_restored) return;
			_restored = true;
			var storage = EngineStorage.Current;
			var stored = storage.GetString(KeyRefresh, "");
			_refreshToken = TokenProtector.Unprotect(stored);
			if (string.IsNullOrEmpty(_refreshToken)) return;
			// A token saved in plain text by an older version is saved protected from now on.
			if (TokenProtector.IsPlain(stored) && TokenProtector.Available)
			{
				storage.SetString(KeyRefresh, TokenProtector.Protect(_refreshToken));
				storage.Save();
			}

			// Show who it was straight away, even before the network answers.
			Uid = storage.GetString(KeyUid, "");
			DisplayName = storage.GetString(KeyName, "");
			Email = storage.GetString(KeyEmail, "");
			IsGuest = storage.GetBool(KeyAnonymous, true);
			Changed?.Invoke();

			await RefreshAsync();
		}

		/// <summary>A valid ID token for calls to Firebase services, refreshed when it is about to run out. Null when not signed in or offline.</summary>
		public static async Task<string> GetIdTokenAsync()
		{
			if (!IsSignedIn) return null;
			if (DateTime.UtcNow < _expires.AddSeconds(-60) && !string.IsNullOrEmpty(_idToken)) return _idToken;
			return await RefreshAsync() ? _idToken : null;
		}

		/// <summary>One refresh at a time: callers that ask while one is running share its answer.</summary>
		static async Task<bool> RefreshAsync()
		{
			if (_refreshing != null) return await _refreshing;
			var refresh = RefreshOnceAsync();
			_refreshing = refresh;
			try
			{
				return await refresh;
			}
			finally
			{
				if (_refreshing == refresh) _refreshing = null;
			}
		}

		static async Task<bool> RefreshOnceAsync()
		{
			if (string.IsNullOrEmpty(_refreshToken) || !IsConfigured) return false;
			var session = _session;
			var (ok, status, text) = await Post(FirebaseRest.RefreshUrl(Config.ApiKey), FirebaseRest.RefreshBody(_refreshToken), "application/x-www-form-urlencoded");
			// Signed out (or in as someone else) while this was on its way: the answer is for a session that no longer exists.
			if (session != _session) return false;
			var response = ok ? AuthResponse.Parse(text) : null;
			if (response == null || string.IsNullOrEmpty(response.Token))
			{
				// Offline keeps the remembered player; a refusal means the session is over, so start clean.
				if (!ok && FirebaseRest.RefreshEndsSession(status, text))
				{
					ForgetLocal();
					Changed?.Invoke();
				}
				return false;
			}
			Adopt(response, null);
			return true;
		}

		// ---------------------------------------------------------------- signing in

		/// <summary>Signs in as a guest: a real Firebase user without a name or an email, for someone who just wants to play.</summary>
		public static async Task<bool> SignInAsGuestAsync()
		{
			if (IsSignedIn) return true;
			return await Run(async () =>
			{
				var session = _session;
				var (ok, _, text) = await Post(FirebaseRest.SignUpUrl(Config.ApiKey), FirebaseRest.AnonymousBody(), "application/json");
				if (session != _session) return "Sign-in was cancelled.";
				var response = ok ? AuthResponse.Parse(text) : null;
				if (response == null || string.IsNullOrEmpty(response.Token)) return Describe(text, "Could not reach the account service.");
				Adopt(response, true);
				return null;
			});
		}

		/// <summary>
		/// Signs in with Google through the browser (Windows). When this device already has a guest, the guest becomes the Google
		/// account and keeps its uid.
		/// </summary>
		public static async Task<bool> SignInWithGoogleAsync()
		{
			if (!GoogleAvailable) { LastError = "Google sign-in is not set up for this platform yet."; return false; }
#if UNITY_STANDALONE || UNITY_EDITOR
			return await Run(async () =>
			{
				_signInCancel?.Dispose();
				_signInCancel = new CancellationTokenSource();
				var cancel = _signInCancel.Token;
				var session = _session;

				var idToken = await GoogleIdTokenAsync(cancel);
				if (cancel.IsCancellationRequested || session != _session) return "Google sign-in was cancelled.";
				if (string.IsNullOrEmpty(idToken)) return LastError.Length > 0 ? LastError : "Google sign-in was cancelled.";

				// A guest links Google to its own uid. Without a fresh guest token the link cannot be made, and signing in
				// unlinked would silently leave the guest's progress behind, so stop instead.
				string link = null;
				if (IsSignedIn && IsGuest)
				{
					link = await GetIdTokenAsync();
					if (session != _session) return "Google sign-in was cancelled.";
					if (string.IsNullOrEmpty(link)) return "Could not reach the account service to keep your guest progress. Try again when you are online.";
				}

				var (ok, _, text) = await Post(FirebaseRest.SignInWithIdpUrl(Config.ApiKey), FirebaseRest.IdpBody(idToken, link), "application/json");
				if (cancel.IsCancellationRequested || session != _session) return "Google sign-in was cancelled.";
				var response = ok ? AuthResponse.Parse(text) : null;

				// The Google account already belongs to another player: sign in to that account. The guest stays behind.
				if (link != null && (FirebaseRest.IsAlreadyLinked(text) || FirebaseRest.IsAlreadyLinked(response?.errorMessage)))
				{
					(ok, _, text) = await Post(FirebaseRest.SignInWithIdpUrl(Config.ApiKey), FirebaseRest.IdpBody(idToken), "application/json");
					if (cancel.IsCancellationRequested || session != _session) return "Google sign-in was cancelled.";
					response = ok ? AuthResponse.Parse(text) : null;
				}

				if (response == null || string.IsNullOrEmpty(response.Token)) return Describe(response?.errorMessage ?? text, "Google sign-in was refused.");
				Adopt(response, false);
				return null;
			});
#else
			await Task.CompletedTask;
			return false;
#endif
		}

		/// <summary>Forgets this device's session. The Firebase user stays; signing in again brings it back.</summary>
		public static void SignOut()
		{
			CancelSignIn();
			ForgetLocal();
			Changed?.Invoke();
		}

		/// <summary>
		/// Gives up a Google sign-in that is waiting for the browser. The pending <see cref="SignInWithGoogleAsync"/> returns false
		/// with "cancelled", and an answer that still arrives is ignored. Call it when the player picks Guest or goes Back.
		/// </summary>
		public static void CancelSignIn()
		{
			_signInCancel?.Cancel();
		}

		/// <summary>Deletes the Firebase user itself. Used by tests that create a throwaway guest, and available to a "delete my account" button.</summary>
		public static async Task<bool> DeleteAccountAsync()
		{
			var token = await GetIdTokenAsync();
			if (token == null) return false;
			var (ok, _, _) = await Post(FirebaseRest.DeleteUrl(Config.ApiKey), FirebaseRest.IdTokenBody(token), "application/json");
			if (ok) SignOut();
			return ok;
		}

		static async Task<bool> Run(Func<Task<string>> work)
		{
			if (Busy) return false;
			if (!IsConfigured)
			{
				LastError = NotConfigured;
				Changed?.Invoke();
				return false;
			}
			Busy = true;
			LastError = "";
			Changed?.Invoke();
			try
			{
				var error = await work();
				if (error != null) LastError = error;
				return error == null;
			}
			catch (Exception exception)
			{
				LastError = exception.Message;
				return false;
			}
			finally
			{
				Busy = false;
				Changed?.Invoke();
			}
		}

		static void Adopt(AuthResponse response, bool? guest)
		{
			_idToken = response.Token;
			_refreshToken = !string.IsNullOrEmpty(response.Refresh) ? response.Refresh : _refreshToken;
			_expires = DateTime.UtcNow.AddSeconds(response.Seconds);
			Uid = !string.IsNullOrEmpty(response.Uid) ? response.Uid : Uid;
			if (!string.IsNullOrEmpty(response.displayName)) DisplayName = response.displayName;
			if (!string.IsNullOrEmpty(response.email)) Email = response.email;
			if (guest.HasValue) IsGuest = guest.Value;

			var storage = EngineStorage.Current;
			storage.SetString(KeyRefresh, TokenProtector.Protect(_refreshToken));
			storage.SetString(KeyUid, Uid);
			storage.SetString(KeyName, DisplayName);
			storage.SetString(KeyEmail, Email);
			storage.SetBool(KeyAnonymous, IsGuest);
			storage.Save();
			Changed?.Invoke();
		}

		static void ForgetLocal()
		{
			_session++;
			_idToken = "";
			_refreshToken = "";
			_expires = DateTime.MinValue;
			Uid = "";
			DisplayName = "";
			Email = "";
			IsGuest = false;
			var storage = EngineStorage.Current;
			storage.Delete(KeyRefresh);
			storage.Delete(KeyUid);
			storage.Delete(KeyName);
			storage.Delete(KeyEmail);
			storage.Delete(KeyAnonymous);
			storage.Save();
		}

		/// <summary>Forgets the loaded state so the next <see cref="RestoreAsync"/> reads storage again. For tests.</summary>
		public static void ResetForTests()
		{
			_restored = false;
			ForgetLocal();
		}

		/// <summary>Drops what is in memory but keeps what is saved, as a new start of the game would. For tests.</summary>
		public static void SimulateRestartForTests()
		{
			_restored = false;
			_session++;
			_idToken = "";
			_refreshToken = "";
			_expires = DateTime.MinValue;
			Uid = "";
			DisplayName = "";
			Email = "";
			IsGuest = false;
		}

		static string Describe(string text, string fallback)
		{
			if (string.IsNullOrEmpty(text)) return fallback;
			if (text.Contains("OPERATION_NOT_ALLOWED")) return "This sign-in method is not turned on for the project.";
			if (text.Contains("INVALID_IDP_RESPONSE") || text.Contains("invalid_grant")) return "Google did not accept the sign-in. Try again.";
			if (text.Contains("CREDENTIAL_ALREADY_IN_USE")) return "That Google account is already linked to another player.";
			return fallback;
		}

		// ---------------------------------------------------------------- http

		static async Task<(bool ok, long status, string text)> Post(string url, string body, string contentType)
		{
			using (var request = new UnityWebRequest(url, "POST"))
			{
				request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
				request.downloadHandler = new DownloadHandlerBuffer();
				request.SetRequestHeader("Content-Type", contentType);
				request.timeout = 15;
				await request.SendWebRequest();
				var text = request.downloadHandler != null ? request.downloadHandler.text : "";
				var ok = request.result == UnityWebRequest.Result.Success;
				return (ok, request.responseCode, ok ? text : string.IsNullOrEmpty(text) ? request.error : text);
			}
		}

#if UNITY_STANDALONE || UNITY_EDITOR
		/// <summary>Google's installed-app flow: the browser signs in, Google redirects to a one-shot listener on this machine, and the code is exchanged for an ID token.</summary>
		static async Task<string> GoogleIdTokenAsync(CancellationToken cancel)
		{
			var verifier = FirebaseRest.NewVerifier();
			var state = FirebaseRest.NewVerifier();
			var port = FreePort();
			var redirect = "http://127.0.0.1:" + port + "/";

			using (var listener = new HttpListener())
			{
				listener.Prefixes.Add(redirect);
				try
				{
					listener.Start();
				}
				catch (Exception exception)
				{
					LastError = "Could not listen for Google's answer: " + exception.Message;
					return null;
				}

				Application.OpenURL(FirebaseRest.GoogleAuthUrl(Config.GoogleDesktopClientId, redirect, FirebaseRest.Challenge(verifier), state));

				// Requests without our state (a browser prefetch, another page, someone probing the port) are answered and ignored.
				var deadline = Task.Delay(TimeSpan.FromMinutes(3), cancel);
				string code, error;
				while (true)
				{
					var waiting = listener.GetContextAsync();
					var first = await Task.WhenAny(waiting, deadline);
					if (first != waiting)
					{
						LastError = cancel.IsCancellationRequested ? "Google sign-in was cancelled." : "Google sign-in timed out.";
						return null;
					}

					var context = await waiting;
					var query = context.Request.QueryString;
					var ours = query["state"] == state;
					code = ours ? query["code"] : null;
					error = ours ? query["error"] : null;
					var answer = Encoding.UTF8.GetBytes("<html><body style=\"font-family:sans-serif;background:#121111;color:#eee;text-align:center;padding-top:20vh\"><h2>"
						+ (ours && code != null ? "Signed in. You can close this window and go back to the game." : "Sign-in did not finish. You can close this window.")
						+ "</h2></body></html>");
					context.Response.ContentType = "text/html; charset=utf-8";
					context.Response.OutputStream.Write(answer, 0, answer.Length);
					context.Response.Close();
					if (ours) break;
				}

				if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code))
				{
					LastError = error == "access_denied" ? "Google sign-in was cancelled." : "Google sign-in did not finish.";
					return null;
				}
				if (cancel.IsCancellationRequested) { LastError = "Google sign-in was cancelled."; return null; }

				var (ok, _, text) = await Post(FirebaseRest.GoogleTokenUrl, FirebaseRest.GoogleExchangeBody(Config.GoogleDesktopClientId, Config.GoogleDesktopClientSecret, code, verifier, redirect), "application/x-www-form-urlencoded");
				var response = ok ? AuthResponse.Parse(text) : null;
				if (response == null || string.IsNullOrEmpty(response.id_token))
				{
					LastError = Describe(text, "Google did not return a sign-in.");
					return null;
				}
				return response.id_token;
			}
		}

		static int FreePort()
		{
			var listener = new TcpListener(IPAddress.Loopback, 0);
			listener.Start();
			var port = ((IPEndPoint)listener.LocalEndpoint).Port;
			listener.Stop();
			return port;
		}
#endif
	}
}
