# Redweir City, Phase 008-C functional build

The standard build/Map_A/Field/Market and existing characters are unchanged.
The dedicated Redweir Windows player uses the normal login, character creation,
inventory and movement stack and has no scripted input. It is opt-in only:
use the same approved profile and SHA for the authenticated server and client.
The city is safe and remains pass-through; no new portal is introduced.

## Build

From this checkout publish the ordinary .NET server (Tools/Publish-Server.ps1)
to rebuild both server and the Unity Shared DLL from the same source.
The Unity 6000.7.0f1 batch build method is RedweirProductionBuild.Windows,
output Builds/Redweir-Client/Eternal.exe.
FoundationBuild.Windows and EditorBuildSettings are unchanged.
The pinned profile is Shared/Data/Maps/Redweir_C4b.re003, SHA-256
e90289c67b67e9ba0f7da5eabb6a277483f30850edc7cb601cae33bd13b0ab81.
The LF-normalized scene SHA-256 is de5093cd8a47f0fe506efea5e2af8bf60b1e5c9b1876aa30e8ae9a67857d71ab.
These pins apply to SAN-RW-WALKABILITY-HOTFIX-001 on Main. Use the matching
client and server together. The local test package uses its own database.
See [walkability verification](SAN-RW-WALKABILITY-HOTFIX-001.md) for scope.
The single removed serialized component was the inactive-in-gameplay SurveyLab
harness; no authored transforms, terrain, material or lightmap changes were made.

## Run (operator-controlled; does not start automatically)

Set RE_PROFILE to the absolute path of the approved profile above;
set RE_HASH to the full pinned SHA above. Run both processes with
--redweir-gameplay --ip 127.0.0.1 --port <dedicated non-default port>.
On the server also supply a dedicated test/deployment --db <path>.
Keep the same database for reconnect; do not seed a production database.
Without explicit mode a new account still creates on Map_A.
In explicit city mode a newly created character starts at the authored C4b
spawn via the normal character-create call. Existing noncity characters retain
their map; incompatible/inactive stored Redweir revisions are rejected without
updating the record. Market preview and legacy unauthenticated mode cannot be
combined with city mode. The stored revision tag is intentionally not sent as a
wire map ID; clients see Redweir_City.

## Focused acceptance after build, not a prior result

- Verify layout/lighting pack, normal camera click and independent authority
  with exact same profile manifest and two local authenticated clients.
- Create/auth/select/enter one new account without DB seeding, verify City spawn;
  move using the normal controls, close/reopen same CID and verify SQLite
  consistency/positions/inventory. A separate disposable deterministic position
  fixture may be used only for shared-route verification, not for this check.
- Verify no-flag new account still starts Map_A; reject disabled/wrong city
  revision without altering the saved actor, and keep baseline Field/Market
  behavior. Do not add a portal or change production settings for the test.
