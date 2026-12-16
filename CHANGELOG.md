# Changelog

All notable changes to this package are documented in this file. Since 0.3.0 the entries are written by
[Changesets](https://github.com/changesets/changesets) when the release pull request is merged; do not edit
the new sections by hand. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.0.0/) and
the package adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## 0.3.0

Fixes from the November 2026 code review:

- A guest who signs in with a Google account that already belongs to another player now signs in to that account. Without a fresh guest token the link is refused instead of silently signing in unlinked.
- Sign-out drops answers still on their way (session counter); refreshes run one at a time; any HTTP 400 from the token service ends the saved session and raises `Changed`.
- `CancelSignIn()` gives up a Google sign-in waiting for the browser; the local listener ignores requests without the matching `state`.
- The saved refresh token is encrypted with DPAPI on Windows (`TokenProtector`); old plain tokens are still read.
- Firestore error answers and the lord profile are read with shape checks. README: the OAuth client file is not secret inside a build.
- **Breaking:** `GameAccount.Config` starts empty (`IsConfigured` false, sign-in answers "not set up") until the game sets its project with `FirebaseConfig.Create(apiKey, projectId)`. `FirebaseConfig.Temnorid` and `LordProfile` moved to `temnorid-shell`.
- The live guest test reads its Firebase project from `ITKP_FIREBASE_API_KEY` and `ITKP_FIREBASE_PROJECT`.
- Engine dependencies are declared in `package.json`, so a registry resolves the whole tree.

## 0.2.0

- `FirestoreRest` (pure: addresses, patch body, `updateMask.fieldPaths`, `currentDocument.updateTime` precondition, Firestore typed values to and from Newtonsoft `JToken`) and `FirestoreClient` (get a document, patch chosen fields of an existing document as the signed-in player; the sender is replaceable for tests). Never creates a document.
- The package now needs `com.unity.nuget.newtonsoft-json`.

## 0.1.0

- `GameAccount`: guest and Google sign-in over Firebase REST, restore, refresh, sign out, delete.
