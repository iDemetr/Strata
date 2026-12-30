---
name: recognition-cases
description: Recognition acceptance cases for groups 1 through 4.
genre: reference
mode: DocumentMode
status: live
---

# Recognition cases · Groups 1–4

[Recognition specification](RecognitionSpecification.md) owns the shared contract.

## Group 1 Names, variants and maintenance

Prefer the nearest matching product name for a recommendation. Treat launcher
and architecture suffixes as possible variants, including 64, x64, 86 and x86.
Keep each executable selectable and preserve distinct nested utilities. Lower
the priority of helper and service candidates. Recognize `Uninstall <product>.exe`
and `uninst.exe` as maintenance when the pattern fits, with the exception in
[G8-01](RecognitionRoleCases.md#g8-01). A name match never confirms a variant or a launch target.

Compare normalized names without case or punctuation differences. Prefer an
exact product stem over a recognized launcher or architecture suffix, then
prefer the closest supported variant. Show equal evidence as a tie. Use a
stable lexical ordering of paths to display ties without selecting a target.
Do not treat arbitrary trailing digits as architecture.

    Example/
      Example.exe                 preferred candidate
      ExampleLauncher.exe         alternate candidate
      Example64.exe               architecture variant
      ExampleService.exe          service hypothesis
      Uninstall Example.exe       maintenance

If the base and variant have equal supporting evidence, show both without a
selected target. A nested utility remains explicitly selectable.

| Case | Expected interpretation | Counterexample to retain |
| --- | --- | --- |
| <a id="g1-01"></a>G1-01 | Recommend the closest product stem among base and architecture variants. Lower helper and service priority. | A separately named utility can be launched by explicit selection. |
| <a id="g1-02"></a>G1-02 | Prefer the client over helper, service, renderer and crash reporter. Keep maintenance separate. | A renderer name alone cannot establish a second product. |
| <a id="g1-03"></a>G1-03 | Prefer the direct matching application over the product-named uninstaller. | The uninstaller's matching stem does not make it the main target. |
| <a id="g1-04"></a>G1-04 | Retain a spaced product name when comparing the application and its uninstaller. | Removing the maintenance prefix must not create a second product. |
| <a id="g1-05"></a>G1-05 | Prefer the direct matching application and classify the product-named uninstaller separately. | A matching filename without maintenance context can still be ambiguous. |
| <a id="g1-06"></a>G1-06 | Classify the short uninstaller spelling as maintenance beside the matching application. | An unfamiliar short name alone remains unresolved. |
| <a id="g1-07"></a>G1-07 | Recommend the matching application while retaining its maintenance entry. | A standalone nested tool remains independently selectable. |
| <a id="g1-08"></a>G1-08 | Prefer the direct multiword application and preserve the uninstall evidence. | A product-named maintenance file cannot establish identity by itself. |

## Group 2 Suites and multiple entry points

Prefer a root entry point when the evidence supports it. A deeper search adds
alternatives and must surface conflicts such as bin versus UI candidates.
Use simple name similarity without a dictionary of editions. Represent
`Contains`, `Uses` and possible duplicate relationships separately with evidence
and uncertainty in the required graph. Do not generate a product card for
every executable.

Root preference applies only when the root candidate has supporting evidence.
Retain the deeper candidate and its evidence even when the root ranks first.
If the evidence is contradictory, show the conflict and leave the choice to
the operator. A possible duplicate relationship must not collapse distinct
catalog identities. `Uses` does not imply ownership or containment.

    Suite/
      broker.exe                  supporting process
      tray.exe                    supporting process
      bin/Suite.exe               launch candidate
      ui/Suite.exe                launch candidate

When only broker and tray are present at the root and the two nested launch
candidates have equal evidence, leave the target unresolved. Stable ordering
serves display only. For a suite with a nested archive product, a CLI belonging
to the suite remains a suite variant and must not be assigned to the archive.

| Case | Expected interpretation | Counterexample to retain |
| --- | --- | --- |
| <a id="g2-01"></a>G2-01 | Prefer the root application when supported. Show broker, guardian and tray as competing or supporting roles. | A deeper UI can conflict with the root recommendation. |
| <a id="g2-02"></a>G2-02 | Compare the edition-bearing executable by simple similarity. Separate the crash handler. | A new edition name must not require a predefined edition dictionary. |
| <a id="g2-03"></a>G2-03 | Allow a nested archive tool as a distinct product hypothesis. Keep the shell CLI with the shell when established. | A diagnostic executable is not a separate product solely because it exists. |
| <a id="g2-04"></a>G2-04 | Keep competing shell entry points unresolved when evidence cannot select one. | Two names under one root do not prove one installation identity. |
| <a id="g2-05"></a>G2-05 | Prefer the named UI candidate while retaining package tools and restart helpers as utilities. | A utility may be selected explicitly without creating a product card for each helper. |
| <a id="g2-06"></a>G2-06 | Prefer the archive UI and retain command-line variants with their roles. | A command-line tool can also be independently installed elsewhere. |

## Group 3 Games and distribution platforms

Do not bind game identity to a distribution platform. Distinguish bootstrapper,
editor, mod tools and server targets from the game. A server may have its own
passport and a child relationship. Distribution is different from dependency.
Preserve uncertainty when the game and tools cannot be separated.

    Game/
      Game.exe                    game candidate
      bootstrap.exe               distribution helper
      server/Game.exe             server candidate if independently confirmed

The server receives its own passport when confirmed. Record a child
relationship only with evidence. Identical stems at different locations do not
prove identical roles. A distributor alone does not establish `Uses`.

| Case | Expected interpretation | Counterexample to retain |
| --- | --- | --- |
| <a id="g3-01"></a>G3-01 | Separate the bootstrapper from the named game candidate. | A platform bootstrapper alone does not establish a game. |
| <a id="g3-02"></a>G3-02 | Retain competing game, editor and packaging interpretations when names are abbreviated. | An editor can be an independent product with additional evidence. |
| <a id="g3-03"></a>G3-03 | Prefer the game candidate and retain the mod-test tool separately. | A mod tool is not automatically a second game. |
| <a id="g3-04"></a>G3-04 | Allow a server its own passport and a child relationship when explicitly established. | Architecture variants alone do not prove separate server identity. |

## Group 4 Nested engines and copies

Keep nested engines and archive tools as relationship hypotheses. A temporary
location is never cleanup authorization. Confirmed copies of one product must
share one display card with version comparison. Actions remain specific to the
selected copy and its passport.

    Shell/
      Shell.exe                   shell candidate
      engine/Engine.exe           nested engine candidate
      tools/Archive.exe           nested archive candidate

The shell and engine are distinct hypotheses. Do not infer a game from this
layout. An independently installed engine elsewhere remains a separate instance.

| Case | Expected interpretation | Counterexample to retain |
| --- | --- | --- |
| <a id="g4-01"></a>G4-01 | Keep the shell and its nested engine as distinct hypotheses. | A standalone engine installation is possible. |
| <a id="g4-02"></a>G4-02 | Retain nested engine and archive-tool candidates with their evidence. | A temporary working folder does not authorize removal. |
| <a id="g4-03"></a>G4-03 | Present two confirmed copies under one card with separate versions and selection. | Identical names do not prove identical installation identity. |
