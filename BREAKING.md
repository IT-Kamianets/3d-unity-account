# Breaking changes

What games must change when they move to a new version of this package. Newest first. While the package is
`0.x`, a breaking change is a `minor` bump; list it here in the same pull request.

## 0.4.0

Needs Unity 6000.7 or newer. Upgrade the project first, or stay on the previous tag. No API was removed.

## 0.3.0

- `GameAccount.Config` starts empty (`IsConfigured` is false and sign-in answers "not set up") until the game sets
  its project with `FirebaseConfig.Create(apiKey, projectId)`.
- `FirebaseConfig.Temnorid` and `LordProfile` moved to `temnorid-shell`.
- The live guest test reads its Firebase project from `ITKP_FIREBASE_API_KEY` and `ITKP_FIREBASE_PROJECT`.

## 0.2.0

None. Adds `FirestoreRest` and `FirestoreClient`; the package now needs `com.unity.nuget.newtonsoft-json`.

## 0.1.0

First release; nothing to migrate.
