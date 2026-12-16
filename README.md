# 3d-unity-account

The player's account for games on the IT Kamianets 3D Engine: a Firebase user (guest or Google), over REST, in the game's own Firebase project. Temnorid games get the shared Lords project from `temnorid-shell`.

### Install

In Unity open Window > Package Manager > + > Add package from git URL and enter the URL with the version tag:

```text
https://github.com/IT-Kamianets/3d-unity-account.git#v<version>
```

or add it to `Packages/manifest.json` of the game (pin a tag, never a branch):

```json
{
  "dependencies": {
    "com.itkamianets.3d-unity-account": "https://github.com/IT-Kamianets/3d-unity-account.git#v0.3.0"
  }
}
```

The versions are the tags `v0.3.0`, `v0.4.0` and so on, listed on the [releases page](https://github.com/IT-Kamianets/3d-unity-account/releases) with their changelog. Unity needs 6000.6 or newer. The package needs `com.itkamianets.3d-unity-core`.

### Logic

`GameAccount` (static) talks to Firebase Authentication through its REST API, so there is no Firebase SDK and it behaves the same on Windows, Android and iOS.

- **Guest:** `SignInAsGuestAsync()` makes an anonymous Firebase user. Nothing to type, nothing to set up.
- **Google (Windows):** `SignInWithGoogleAsync()` opens the browser, Google redirects to a one-shot listener on `127.0.0.1`, the code is exchanged (PKCE) for a Google ID token, and Firebase signs the player in with it. If the device already has a guest, the guest becomes the Google account and keeps its uid, so progress is not lost.
- **Restore:** `RestoreAsync()` brings back the last player from saved tokens (`EngineStorage`) and refreshes them. `GetIdTokenAsync()` returns a valid ID token for other Firebase calls, refreshed when it is about to expire.
- Offline is normal: the remembered player shows at once and the game plays on.
- `GoogleAvailable` is true when the game has the Google Desktop OAuth client: the JSON Google lets you download for the client, as `Assets/Resources/account-oauth.json` (every game git-ignores it, so it stays out of the repositories). It is not secret in a build: every Windows build made on that machine carries it, and anyone with the build can read it. Google treats installed-app secrets this way, and PKCE protects the sign-in itself. Phone builds do not need it (Google is not offered there yet), so leave it out of them. Keep one copy at the path `ShellSceneKit.OauthSourcePath` names (`~/.itkp/google-oauth-desktop.json` by default); `ShellSceneKit.BuildBoot` copies it into the game when the game's `.gitignore` covers the file, and never overwrites a different copy unless asked. The saved refresh token is encrypted for the Windows user (DPAPI) on Windows. Android and iOS need their own OAuth clients (Android: package name and SHA-1; iOS: client id) and a native sign-in step, so on phones only the guest is offered for now.

`GameAccount.Config` starts empty: a game sets its project with `FirebaseConfig.Create(apiKey, projectId)` (the web configuration is public; access is decided by the Firestore rules, not by the key). Until then `IsConfigured` is false, sign-in answers "not set up" and the game plays offline. The Lords project and `LordProfile` live in `temnorid-shell`.

### Firestore

`FirestoreClient.ForAccount()` reads and patches documents as the signed-in player, over REST: the project is `GameAccount.Config.ProjectId`, the ID token `GameAccount.GetIdTokenAsync()` (sent as a bearer token, never logged).

- `GetAsync("users/{uid}/progress/...")` gives a `FirestoreDocument` (its `UpdateTime`, its fields as plain Newtonsoft JSON).
- `PatchAsync(path, data, fieldPaths, updateTime)` changes only the named top-level fields (`updateMask.fieldPaths`) of an **existing** document; with `updateTime` the write fails with `FirestoreStatus.Conflict` if the document has changed since it was read, and without it `currentDocument.exists=true` still stops the patch from creating the document.
- `FirestoreRest` converts Firestore's typed values (`integerValue`, `doubleValue`, `mapValue`, `arrayValue`, `timestampValue`, ...) to and from `JToken`, and builds the addresses and bodies as pure functions.
- Statuses are words (`Ok`, `NotFound`, `Conflict`, `Denied`, `Failed`); messages never contain the answer's text or the document address, which hold uids.

### Status

v0.2: Firestore get and patch (4 more edit-mode tests, none reaches the network). v0.1: guest sign-in, Google sign-in on Windows (needs the Desktop OAuth client), restore, token refresh, sign out, delete account. 8 edit-mode tests (PKCE against the RFC 7636 example, request building, answer parsing) and an explicit live test that makes a throwaway guest in the real project, refreshes and restores it, and deletes it.

### Roadmap

- Google sign-in on Android and iOS (native sign-in, then the same `signInWithIdp` call).
