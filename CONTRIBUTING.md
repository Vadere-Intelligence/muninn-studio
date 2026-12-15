# Contributing to Muninn

Thanks for thinking about it. Muninn is a desktop app made of a .NET engine and an Electron and React interface, so a change usually touches one of two worlds. This page tells you how to build it, test it and send a change that is easy to review.

By taking part you agree to the [Code of Conduct](CODE_OF_CONDUCT.md). By contributing you agree that your work is released under the project's licence, **GPL-3.0-or-later**.

## Before you start

- For anything bigger than a small fix, open an issue first and say what you want to do. It saves you from writing something that does not fit.
- Security problems do not go in public issues: see [SECURITY.md](SECURITY.md).
- Look at the [developer guide](docs/DEVELOPMENT.md) for the layout of the repository and how the pieces talk to each other ([docs/APP_API.md](docs/APP_API.md) is the contract between the app and the engine).

## Setting up

You need the .NET SDK 10 and Node.js 26 with npm (what the CI uses; older versions are not tested). ffmpeg and ffprobe on your `PATH` are needed to run the app and some tests. For the disc tests on Linux, also `dvdauthor` and `genisoimage` or `xorriso`.

```bash
git clone <the repository> && cd <folder>
npm ci                  # or npm install; installs Electron and the workspaces (renderer, app)
npm run build           # renderer bundle + dotnet build -c Release
npm run app:dev         # the app with hot reload
```

The AI models are not in the repository. Tests that need them are tagged `Requires=Models` and the CI skips them. To run them locally, install the models (`tools/export-models/setup_models.sh`, see the README) and set `MUNINN_TOOLS`.

## Tests

Run what is relevant to your change, and all of it before you open a pull request.

```bash
dotnet test Muninn.sln -c Release                       # engine (xUnit)
dotnet test Muninn.sln -c Release --filter "Requires!=Models"   # same, without the model tests (what the CI runs)
npm test -w renderer                                    # renderer (vitest)
npm test -w app                                         # app (vitest), includes the i18n guard
npm run app:build                                       # type-checks and builds the app
npm run e2e:smoke -w app                                # the main flow in the real app, about 5 minutes
npm run e2e -w app                                      # the whole end-to-end battery
```

The end-to-end tests open the real Electron app, so they need a screen (and a GPU for WebGL2). See [app/e2e/README.md](app/e2e/README.md) for the variables they read (`MUNINN_TOOLS`, `MUNINN_LANG` and others). You do not have to run the full battery for a small change, but run the smoke test if you touched the editor or the export.

Add or update a test with every behaviour change. A bug fix should come with a test that fails without the fix.

## Code conventions

- **Code in English**: identifiers, comments, file names, web and API routes, commit messages. Visible text is the exception, see below.
- **Braces always.** `if`, `else`, `for`, `while` and `foreach` bodies are in `{ }`, even for one line, in both C# and TypeScript.
- **Interface text goes through the catalogues.** Never write a visible string in a component or in the engine. Add the key to both `app/src/locales/en/<area>.json` and `app/src/locales/es/<area>.json` (engine messages: `src/Muninn.Core/Localization/{en,es}/`). `app/test/i18nGuard.test.ts` fails on text that bypasses them, and `app/test/i18n.test.ts` fails when the two catalogues have different keys. Placeholders are `{name}`, never string concatenation; plurals use `_one` and `_other`. The rules and the glossary are in [docs/I18N.md](docs/I18N.md).
- **Languages:** the English catalogue is British English; the Spanish one is Spanish from Spain (not Latin American). Write natural text, not a word-for-word translation.
- **Formatting:** follow what the file next to yours does. In the renderer and the app, TypeScript is strict. In .NET, nullable reference types are on.
- **No refactors in passing.** Keep a pull request about one thing. If you see something to tidy, send it separately.
- **Dependencies:** think twice before adding one. Check its licence is compatible with GPL-3.0-or-later and add it to [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
- **Models and large files stay out of git.** Models are fetched by the setup scripts and listed in `tools/export-models/MODELS.md` with their source, licence and SHA-256.

## Commits and pull requests

- Commit messages in English, imperative, with a short subject (about 70 characters) that says what changes: `Fix crash when a folder has no photos`. A scope prefix is welcome when it helps (`i18n: ...`, `disc: ...`). Use the body to explain why when it is not obvious.
- One logical change per commit where you can; keep the history readable.
- Open the pull request against `main`. Fill in the template: what and why, how you tested it, screenshots for interface changes (dark and light, if both are affected).
- The CI runs the .NET, renderer and app tests on Linux and Windows, and a few e2e journeys of the app on Linux with software OpenGL. It needs to be green.
- Be patient and kind in reviews. This is a small project and review takes time.

## Reporting bugs and asking for features

Use the issue templates. For a bug, the operating system, the Muninn version (Settings, About), your GPU and the server log (`logs/server.log` inside Muninn's cache folder) make the difference. Attach the log only after you have checked it for paths or names you would rather not share.

## Licence

Contributions are accepted under GPL-3.0-or-later. Do not paste code from projects with incompatible licences, and say where anything you did not write yourself comes from.
