## Testing the app: never touch Chris's real file

- Chris's real ledger is Chris.ldg (and its -journal file), in ~/Ledger. Never open, copy into, edit or save over it, or any dated backup of it ("Chris 2026-12-15.ldg" etc.). The same goes for ChrisFinances-*.ldg (e.g. ChrisFinances-2026.12.04.ldg) and its -journal file: that's real data too.
- Test on a copy: copy Demo.ldg (or Test.ldg) into a scratch folder outside Chris's Ledger folder, rename it (e.g. DadBuildTest.ldg), and open only that copy. For a Quicken import test, use core/tests/fixtures/sample.qif, not Chris's QIF, and save the new file into the scratch folder too.
- Before launching a dev build, check what it opens on start. If it reopens the last file and that is Chris.ldg, clear that setting first (back up the settings file and restore it afterward), or start the build with no file and open the test copy from File > Open.
- In every Open and Save dialog, type the full path to the scratch file. Don't accept the folder the dialog suggests, which is usually Chris's Ledger folder.
- Chris's installed Ledger may be running with Chris.ldg open. Leave it alone: don't click in it, don't quit it, and make sure you're driving the dev build (check the window title shows the test file's name).
- When done, confirm Chris.ldg's modified time hasn't changed, close the dev build normally (not force-quit), and restore any settings you changed.

## Installing a local build: don't use a build number a release will use

- Check for Updates (Sparkle) compares build numbers only, and a release's number comes from its tag: major*10000 + minor*100 + patch (0.5.6 is 506, 0.5.7 will be 507).
- A build installed into /Applications from this Mac must keep the version and build number of the last published release (`gh release list`). Never give it the next number. On 2026-12-24 a local build was installed as 0.5.5 build 506; when 0.5.6 (also 506) came out, Check for Updates didn't offer it.
- After tagging a release, replace the local build in /Applications with the published one (`gh release download mac-vX.Y.Z`), once Ledger isn't running.
