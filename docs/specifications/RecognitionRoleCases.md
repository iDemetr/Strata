---
name: recognition-role-cases
description: Recognition acceptance cases for groups 5 through 8.
genre: reference
mode: DocumentMode
status: live
---

# Recognition cases · Groups 5–8

[Recognition specification](RecognitionSpecification.md) owns the shared contract.

## Group 5 System components and runtimes

Keep system components separate from full runtime products. Both standalone
system components and runtime products are full products when confirmed.
Hide both by default through a reversible filter. Establish relationships only
with evidence. Filtering must not remove observations or imply that components
can be removed.

    Runtime/
      Runtime.exe                 product candidate
      service/Service.exe         service hypothesis
      ui/Settings.exe             UI hypothesis

A confirmed standalone component receives its own card and passport. A service
within a product does not receive a separate card merely because it exists.
An ordinary application with modules remains visible by default. Apply the
system filter only to confirmed system components or runtime products.

| Case | Expected interpretation | Counterexample to retain |
| --- | --- | --- |
| <a id="g5-01"></a>G5-01 | Retain the runtime candidate and classify its service and UI components separately. | A service name does not prove a separate product. |
| <a id="g5-02"></a>G5-02 | Keep the system manager and its many tools under review without creating a card per executable. | An independent tool may require its own identity when explicitly established. |

## Group 6 Aliases and game launchers

Store aliases with their source for search and folder hypotheses. Never merge
products solely by alias or folder name. A platform API marker does not establish
game identity.

    Launcher/
      Client.exe                  launcher candidate
      api/PlatformApi.dll         platform evidence only

An alias from an explicit catalog entry and an alias inferred from an observed
folder must retain those different sources. The inferred alias is a search hint
until verified. Neither alias establishes a game identity.

| Case | Expected interpretation | Counterexample to retain |
| --- | --- | --- |
| <a id="g6-01"></a>G6-01 | Preserve launcher aliases and their sources for search while keeping competing entry points. | A shared platform API cannot confirm a particular game. |

## Group 7 Service and user entry points

Keep the principal process distinct from a user-launch entry point, which may be
absent. A service-only product must have a null user-launch target. Platform
plugins for .NET, Qt and Electron are deferred. Their proposed evidence must
remain optional and disableable if evaluated later.

    ServiceProduct/
      ServiceProduct.exe          principal service process
      diagnostics/Tool.exe         utility hypothesis

Without evidence of a user entry point, leave that target null.

| Case | Expected interpretation | Counterexample to retain |
| --- | --- | --- |
| <a id="g7-01"></a>G7-01 | Retain the service and its helpers without inventing a user-launch target. | A runtime sidecar may accompany a helper rather than the product. |

## Group 8 Portable root and uninstall exception

Prefer the portable root executable when supported. Treat the architecture
subdirectory as a possible component. A product whose own name contains
uninstaller terminology must not be excluded by that substring. Distinguish
actual maintenance spellings, including `uninstall.exe`, `unins000.exe`,
`uninst.exe` and `Uninstall <peer>.exe`, using context.

    ExampleUninstaller_5.9.0_portable/
      ExampleUninstaller.exe             root product candidate
      Peer.exe                           separate peer candidate
      Uninstall Peer.exe                 peer maintenance
      win-x64/ExampleUninstaller.exe     architecture component hypothesis

If the root product is itself named with an uninstall-related word, retain it
when the surrounding evidence supports the product. A peer's maintenance file
remains maintenance even when it shares the directory. The root and architecture
executables have the same stem. Prefer the supported root candidate while
retaining the architecture alternative and its evidence. Leave the choice
unresolved if their supporting evidence is equal.

| Case | Expected interpretation | Counterexample to retain |
| --- | --- | --- |
| <a id="g8-01"></a>G8-01 | Prefer the root product even when its name contains uninstaller terminology. Keep architecture and helper targets separate. | A peer's actual uninstall executable remains maintenance. |
