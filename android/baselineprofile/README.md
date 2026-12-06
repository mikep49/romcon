# Baseline profile

The release APK ships the profile in `app/src/release/generated/baselineProfiles/`, so Android compiles RomCon's startup and everyday code ahead of time. Normal builds don't need a device. Make it again after bigger UI changes:

1. Start an emulator or phone with Android 13 or newer, and a dry-run PC: `RomCon.exe --dry-run --data-dir <temp> --port <port>`. Its PIN is in `<temp>\romcon.log` and lasts 3 minutes.
2. From `android/`, run:

   ```
   gradlew :app:generateBaselineProfile
     -Pandroid.testInstrumentationRunnerArguments.romconHost=10.0.2.2
     -Pandroid.testInstrumentationRunnerArguments.romconPort=<port>
     -Pandroid.testInstrumentationRunnerArguments.romconPin=<PIN>
     -Pandroid.injected.androidTest.leaveApksInstalledAfterRun=true
   ```

   `10.0.2.2` is the PC as the emulator sees it. Without the last line, Gradle uninstalls RomCon afterwards, saved PCs and all. If a RomCon signed with another key is installed, uninstall it first, or set `ROMCON_KEYSTORE_PROPERTIES` to a missing file so release builds use the debug key.
3. Commit the changed files in `app/src/release/generated/baselineProfiles/`.

On Windows, a deep checkout path can make the profile pull fail with `cannot create ... Not a directory`; run from a `subst` drive.
