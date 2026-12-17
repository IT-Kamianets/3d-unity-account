# AI.md: 3d-unity-account (for coding agents)

`com.itkamianets.3d-unity-account` is the player's account for games on the IT-Kamianets 3D Engine: a Firebase user
(guest or Google) over the Firebase REST API, with no Firebase SDK, plus a small Firestore REST client. Namespace
`ITKamianets.Engine.Account`, assembly `ITKamianets.Engine.Account` (Runtime only, references
`ITKamianets.Engine.Core`, uses Newtonsoft.Json). Depends on `com.itkamianets.3d-unity-core`. Unity 6000.6. Version in
`package.json`.

## Public API by file

| File | Public API |
| --- | --- |
| `Runtime/GameAccount.cs` | static `GameAccount`: `Config` (get/set `FirebaseConfig`), `IsConfigured`, `IsSignedIn`, `Uid`, `DisplayName`, `Email`, `IsGuest`, `LastError`, `Busy`, `GoogleAvailable`, event `Changed`; `RestoreAsync()`, `GetIdTokenAsync()`, `SignInAsGuestAsync()`, `SignInWithGoogleAsync()`, `SignOut()`, `CancelSignIn()`, `DeleteAccountAsync()`; `ResetForTests()` and `SimulateRestartForTests()` for tests. |
| `Runtime/FirebaseRest.cs` | `FirebaseConfig` (`ApiKey`, `ProjectId`, Google desktop client id and secret, `IsConfigured`, `Create(apiKey, projectId, oauthResource = "account-oauth")`), `OauthFile.Apply`, `AuthResponse`, `LookupResponse`; static `FirebaseRest`: pure URL and body builders and parsers for sign-up, `signInWithIdp`, lookup, delete, token refresh and the Google PKCE flow. |
| `Runtime/FirestoreClient.cs` | `FirestoreClient` (`ForAccount()`, `GetAsync(path)`, `PatchAsync(path, data, fieldPaths, updateTime = null)`), results `FirestoreGetResult` and `FirestorePatchResult`, `enum FirestoreStatus`, `FirestoreRequest` and `FirestoreResponse` (the replaceable sender). |
| `Runtime/FirestoreRest.cs` | `FirestoreRest` (pure: addresses, patch body, `updateMask.fieldPaths`, `currentDocument.updateTime`, Firestore typed values to and from `JToken`), `FirestoreDocument`. |
| `Runtime/TokenProtector.cs` | `TokenProtector`: `Protect`, `Unprotect`, `IsPlain`, `Available` (DPAPI on Windows, so the saved refresh token is not plain text). |
| `Tests/Editor`, `Tests/Runtime` | Edit-mode tests (PKCE, request building, parsing, Firestore); an explicit live guest test in `Tests/Runtime`. |

## Usage rules

- The game sets its project first: `GameAccount.Config = FirebaseConfig.Create(apiKey, projectId)`. Until then
  `IsConfigured` is false, sign-in answers "not set up" and the game plays offline. The web config is public; the
  Firestore rules decide access, not the key.
- Call `RestoreAsync()` at start, then react to `Changed`. Get tokens only through `GetIdTokenAsync()` (refreshed
  when about to expire); never log a token, an uid-bearing address or an answer body.
- A guest that signs in with Google keeps its uid. Offline is normal: the remembered player shows at once.
- `FirestoreClient.PatchAsync` only changes the named top-level fields of an existing document and never creates
  one. Pass `updateTime` from the last read to get `FirestoreStatus.Conflict` on a concurrent change.
- Keep game or project specifics (a Firebase project, `LordProfile`) out of this package: they live in the game
  or in `temnorid-shell`.
- Depends on `3d-unity-core` only among our packages; do not add another `3d-unity-*` dependency.

## Traps

- Google sign-in needs the Desktop OAuth client JSON as `Assets/Resources/account-oauth.json` (git-ignored in every
  game; not secret inside a build). Google is offered on Windows only; phones get the guest.
- A guest signing in with a Google account that already belongs to another player signs in to that account;
  without a fresh guest token the link is refused.
- Sign-out drops answers still in flight (session counter); refreshes run one at a time; an HTTP 400 from the
  token service ends the saved session and raises `Changed`.
- `LiveGuestTests` makes a real throwaway guest and needs `ITKP_FIREBASE_API_KEY` and `ITKP_FIREBASE_PROJECT`;
  it is explicit and never part of CI.
- Every visible file or folder in this package needs its `.meta` with a unique guid, committed. Create C# files
  in Unity (it writes the `.meta`), or write it by hand and check with `node .release/check-package.mjs`. Never
  rename a file without its `.meta`: references use the guid.

## Verification honesty

CI does not run Unity (no license): C# is not compiled and `Tests/` do not run there. CI checks the changeset,
`package.json`, the `.meta` pairs and the release step. Compile and run the Test Runner (EditMode and PlayMode)
in Unity 6000.6 before opening a pull request and say so in it.

## Releasing

Not by hand. Add `.changeset/<topic>.md`; the owner merges; the "chore(release): publish" pull request bumps
`package.json` and writes `CHANGELOG.md`; merging it creates the tag `v<version>` and a GitHub release.
See `AGENTS.md` and `CONTRIBUTING.md`.
