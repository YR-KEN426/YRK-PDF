# Step 5 - App mutation test follow-up

Baseline: tests/Yrk.PdfStudio.Core.Tests/StrykerOutput/2569-11-25.13-59-58/reports/mutation-report.json
Inventory includes only Survived/NoCoverage from the five requested files. Lines/IDs refer to that baseline.

Only BackupMutationTests.cs and VerifiedUpdateSourceMutationTests.cs were added. PrivateTempDirectory and BackupTests.SignaturePng are reused; other original fixture helpers are private.
No src/existing-test changes; no WPF Application collection, windows, or Dispatcher in the new tests.
Private CheckZipDirectory is called via a typed delegate because ZipArchive would otherwise mask missing guards with repeated rejection.
The signature-reader Func constructor bypasses HTTP entirely; it cannot inject an HTTP handler. Stream tests cover limits/UTF8/BOM independently.
No fresh mutation score is claimed. >=80% per file must be measured by a subsequent Stryker run including BackupImportTests.

## Skipped mutants: file:line -> reason

- BackupImportCoordinator.cs:46 -> Timestamp/GUID formatting and the dash do not change snapshot validity or uniqueness; avoid asserting incidental random names. (mutant 6946, NoCoverage)
- BackupImportCoordinator.cs:47 -> Timestamp/GUID formatting and the dash do not change snapshot validity or uniqueness; avoid asserting incidental random names. (mutant 6947, NoCoverage)
- BackupImportCoordinator.cs:47 -> Timestamp/GUID formatting and the dash do not change snapshot validity or uniqueness; avoid asserting incidental random names. (mutant 6948, NoCoverage)
- BackupImportCoordinator.cs:48 -> Repeated link checks overlap writer/Inspect checks; distinguishing them requires a filesystem race. (mutant 6950, NoCoverage)
- BackupImportCoordinator.cs:50 -> Repeated link checks overlap writer/Inspect checks; distinguishing them requires a filesystem race. (mutant 6952, NoCoverage)
- BackupImportCoordinator.cs:52 -> Malformed/equality-boundary snapshots are still rejected by Inspect; public behavior remains the same. (mutant 6953, NoCoverage)
- BackupImportCoordinator.cs:52 -> Malformed/equality-boundary snapshots are still rejected by Inspect; public behavior remains the same. (mutant 6955, NoCoverage)
- BackupImportCoordinator.cs:52 -> Malformed/equality-boundary snapshots are still rejected by Inspect; public behavior remains the same. (mutant 6958, NoCoverage)
- BackupImportCoordinator.cs:52 -> Malformed/equality-boundary snapshots are still rejected by Inspect; public behavior remains the same. (mutant 6959, NoCoverage)
- BackupImportCoordinator.cs:52 -> Malformed/equality-boundary snapshots are still rejected by Inspect; public behavior remains the same. (mutant 6960, NoCoverage)
- BackupImportCoordinator.cs:53 -> Malformed/equality-boundary snapshots are still rejected by Inspect; public behavior remains the same. (mutant 6962, NoCoverage)
- BackupImportCoordinator.cs:53 -> Malformed/equality-boundary snapshots are still rejected by Inspect; public behavior remains the same. (mutant 6963, NoCoverage)
- BackupImportCoordinator.cs:55 -> Repeated link checks overlap writer/Inspect checks; distinguishing them requires a filesystem race. (mutant 6965, NoCoverage)
- BackupManifest.cs:93 -> Empty/dot/trailing-dot/trailing-space parts still fail the final allowlist. Existing path tests exercise rejection. (mutant 7021, Survived)
- BackupManifest.cs:93 -> Empty/dot/trailing-dot/trailing-space parts still fail the final allowlist. Existing path tests exercise rejection. (mutant 7022, Survived)
- BackupManifest.cs:93 -> Empty/dot/trailing-dot/trailing-space parts still fail the final allowlist. Existing path tests exercise rejection. (mutant 7023, Survived)
- BackupManifest.cs:93 -> Empty/dot/trailing-dot/trailing-space parts still fail the final allowlist. Existing path tests exercise rejection. (mutant 7027, Survived)
- BackupManifest.cs:93 -> Empty/dot/trailing-dot/trailing-space parts still fail the final allowlist. Existing path tests exercise rejection. (mutant 7028, Survived)
- BackupManifest.cs:152 -> Length is bounded by an int maximum before casting; checked and unchecked casts cannot differ. (mutant 7143, Survived)
- BackupManifest.cs:156 -> FileShare.Read prevents ordinary concurrent writers; a read-time change or I/O failure needs OS fault injection/racing. (mutant 7148, NoCoverage)
- BackupManifest.cs:159 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7150, NoCoverage)
- BackupManifest.cs:159 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7151, NoCoverage)
- BackupManifest.cs:178 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7168, Survived)
- BackupManifest.cs:183 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7170, Survived)
- BackupManifest.cs:183 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7171, Survived)
- BackupManifest.cs:191 -> Temporary prefix/GUID format/extension are implementation details; atomic write and cleanup still work. (mutant 7176, Survived)
- BackupManifest.cs:191 -> Temporary prefix/GUID format/extension are implementation details; atomic write and cleanup still work. (mutant 7177, Survived)
- BackupManifest.cs:191 -> Temporary prefix/GUID format/extension are implementation details; atomic write and cleanup still work. (mutant 7178, Survived)
- BackupManifest.cs:197 -> Flush-to-disk durability cannot be distinguished by reading the file back in this process; needs power-loss/storage testing. (mutant 7182, Survived)
- BackupManifest.cs:197 -> Flush-to-disk durability cannot be distinguished by reading the file back in this process; needs power-loss/storage testing. (mutant 7183, Survived)
- BackupManifest.cs:199 -> Post-write link recheck needs a filesystem race to distinguish it from the first check. (mutant 7185, Survived)
- BackupReader.cs:27 -> MemoryStream is only read; changing writable has no observable effect. (mutant 7193, Survived)
- BackupReader.cs:32 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7197, Survived)
- BackupReader.cs:32 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7198, Survived)
- BackupReader.cs:56 -> A file at data/temp is also rejected by later directory creation/Prepare; normalized public error is identical. (mutant 7204, Survived)
- BackupReader.cs:61 -> ZipArchive/Extract repeat malformed-ZIP rejection; testing the private guard alone does not kill deletion of this call. (mutant 7211, Survived)
- BackupReader.cs:64 -> MemoryStream is only read; changing writable has no observable effect. (mutant 7215, Survived)
- BackupReader.cs:67 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7216, Survived)
- BackupReader.cs:83 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7224, Survived)
- BackupReader.cs:92 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7229, Survived)
- BackupReader.cs:92 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7230, Survived)
- BackupReader.cs:93 -> For completed staging, nonnull implies existence; difference needs failure before staging or external removal. Existing rejection tests cover the former. (mutant 7231, Survived)
- BackupReader.cs:102 -> mutant 7239 (Survived); new Private_staging_protects_parent_and_child_files_with_current_user_access explicitly checks protected ACLs. Pending Stryker rerun.
- BackupReader.cs:102 -> preserveInheritance=true has no effect for a fresh DirectorySecurity object with no inherited rules when isProtected=true. (mutant 7240, Survived)
- BackupReader.cs:124 -> Offset plus length must equal the positive int ZIP length before slicing, so these casts cannot overflow. (mutant 7269, Survived)
- BackupReader.cs:124 -> Offset plus length must equal the positive int ZIP length before slicing, so these casts cannot overflow. (mutant 7270, Survived)
- BackupReader.cs:148 -> Empty/short ciphertext is still rejected by AES/ZIP with the same normalized read error. (mutant 7304, Survived)
- BackupReader.cs:148 -> Empty/short ciphertext is still rejected by AES/ZIP with the same normalized read error. (mutant 7306, Survived)
- BackupReader.cs:148 -> Empty/short ciphertext is still rejected by AES/ZIP with the same normalized read error. (mutant 7307, Survived)
- BackupReader.cs:159 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7314, Survived)
- BackupReader.cs:159 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7315, Survived)
- BackupReader.cs:164 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7318, Survived)
- BackupReader.cs:164 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7319, Survived)
- BackupReader.cs:165 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7320, Survived)
- BackupReader.cs:177 -> The subsequent & 0xf000 makes signed and unsigned right shifts equivalent. (mutant 7333, Survived)
- BackupReader.cs:194 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7358, Survived)
- BackupReader.cs:205 -> Mixed nonhex hashes are still rejected by Convert.FromHexString; All-to-Any cannot make the import succeed. (mutant 7399, Survived)
- BackupReader.cs:217 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7410, Survived)
- BackupReader.cs:262 -> No fixture producing exactly 16 MiB serialized shapes; do not claim the >= boundary was killed by ordinary shapes. (mutant 7444, NoCoverage)
- BackupReader.cs:265 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7449, NoCoverage)
- BackupReader.cs:275 -> LoadCertificate returns a certificate without a private key; HasPrivateKey=true is unreachable for this loader. (mutant 7457, Survived)
- BackupReader.cs:282 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7467, Survived)
- BackupReader.cs:286 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7470, Survived)
- BackupReader.cs:316 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7497, Survived)
- BackupReader.cs:317 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7498, Survived)
- BackupReader.cs:317 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7499, Survived)
- BackupReader.cs:320 -> Settings without replacement are skipped earlier; overwrite=true on an absent destination has the same effect as false. (mutant 7501, Survived)
- BackupReader.cs:320 -> Settings without replacement are skipped earlier; overwrite=true on an absent destination has the same effect as false. (mutant 7502, Survived)
- BackupReader.cs:358 -> Rewriting equivalent JSON without embedded shapes/existing stamps preserves designs; byte formatting is not the merge contract. (mutant 7534, Survived)
- BackupReader.cs:365 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7543, Survived)
- BackupReader.cs:370 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7545, Survived)
- BackupReader.cs:370 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7546, Survived)
- BackupReader.cs:371 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7547, Survived)
- BackupReader.cs:397 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7558, Survived)
- BackupReader.cs:398 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7559, Survived)
- BackupReader.cs:398 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7560, NoCoverage)
- BackupWriter.cs:32 -> Sources already checks every yielded path, so this is a redundant check. (mutant 7579, Survived)
- BackupWriter.cs:40 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7591, Survived)
- BackupWriter.cs:46 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7594, Survived)
- BackupWriter.cs:46 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7595, Survived)
- BackupWriter.cs:50 -> Total exactly 64 MiB is rejected later when manifest bytes are included, with the same public error. (mutant 7602, Survived)
- BackupWriter.cs:55 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7607, Survived)
- BackupWriter.cs:60 -> 1024 bounded paths and 64-character hashes cannot make the writer manifest reach 1 MiB. (mutant 7612, Survived)
- BackupWriter.cs:60 -> Exact writer total+manifest equality has not been constructed; CopyBounded independently tests the exact aggregate limit. Not claimed killed. (mutant 7614, Survived)
- BackupWriter.cs:64 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7619, Survived)
- BackupWriter.cs:66 -> Writer ZIP from <=64 MiB total and <=1024 entries cannot reach the 80 MiB encrypted limit. (mutant 7621, Survived)
- BackupWriter.cs:66 -> Writer ZIP from <=64 MiB total and <=1024 entries cannot reach the 80 MiB encrypted limit. (mutant 7623, Survived)
- BackupWriter.cs:66 -> Writer ZIP from <=64 MiB total and <=1024 entries cannot reach the 80 MiB encrypted limit. (mutant 7624, Survived)
- BackupWriter.cs:66 -> Writer ZIP from <=64 MiB total and <=1024 entries cannot reach the 80 MiB encrypted limit. (mutant 7625, NoCoverage)
- BackupWriter.cs:69 -> The ZIP is bounded before allocation, so checked/unchecked addition cannot overflow int. (mutant 7626, Survived)
- BackupWriter.cs:81 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7637, Survived)
- BackupWriter.cs:81 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7638, Survived)
- BackupWriter.cs:82 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7639, Survived)
- BackupWriter.cs:112 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7658, Survived)
- BackupWriter.cs:112 -> Clears a private buffer with no caller-owned observable reference; file/exception assertions cannot establish zeroization. No unsafe memory inspection. (mutant 7659, NoCoverage)
- VerifiedUpdateSource.cs:31 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10663, Survived)
- VerifiedUpdateSource.cs:31 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10664, Survived)
- VerifiedUpdateSource.cs:50 -> Internal diagnostic exception text is not pinned; tests check rejection type. (mutant 10668, Survived)
- VerifiedUpdateSource.cs:60 -> ConfigureAwait(false)->true preserves verification/file results without a UI SynchronizationContext. No Dispatcher is created. (mutant 10670, Survived)
- VerifiedUpdateSource.cs:70 -> ConfigureAwait(false)->true preserves verification/file results without a UI SynchronizationContext. No Dispatcher is created. (mutant 10675, Survived)
- VerifiedUpdateSource.cs:71 -> ConfigureAwait(false)->true preserves verification/file results without a UI SynchronizationContext. No Dispatcher is created. (mutant 10677, Survived)
- VerifiedUpdateSource.cs:83 -> Invalid identity also fails subsequent cryptographic verification; no claim that a later rejection kills the earlier guard. (mutant 10682, Survived)
- VerifiedUpdateSource.cs:84 -> Cancellation flows to the reader/Task.Run and repeated checks; isolating these guards needs deterministic scheduling between awaits. (mutant 10683, Survived)
- VerifiedUpdateSource.cs:86 -> Removing this guard still fails cryptographic verification for these inputs; do not use private diagnostic text as an oracle. (mutant 10688, Survived)
- VerifiedUpdateSource.cs:89 -> ConfigureAwait(false)->true preserves verification/file results without a UI SynchronizationContext. No Dispatcher is created. (mutant 10689, Survived)
- VerifiedUpdateSource.cs:91 -> Removing this guard still fails cryptographic verification for these inputs; do not use private diagnostic text as an oracle. (mutant 10693, NoCoverage)
- VerifiedUpdateSource.cs:92 -> ConfigureAwait(false)->true preserves verification/file results without a UI SynchronizationContext. No Dispatcher is created. (mutant 10695, Survived)
- VerifiedUpdateSource.cs:106 -> Invalid identity also fails subsequent cryptographic verification; no claim that a later rejection kills the earlier guard. (mutant 10700, Survived)
- VerifiedUpdateSource.cs:107 -> Cancellation flows to the reader/Task.Run and repeated checks; isolating these guards needs deterministic scheduling between awaits. (mutant 10701, Survived)
- VerifiedUpdateSource.cs:109 -> Removing this guard still fails cryptographic verification for these inputs; do not use private diagnostic text as an oracle. (mutant 10706, NoCoverage)
- VerifiedUpdateSource.cs:112 -> ConfigureAwait(false)->true preserves verification/file results without a UI SynchronizationContext. No Dispatcher is created. (mutant 10710, Survived)
- VerifiedUpdateSource.cs:124 -> ConfigureAwait(false)->true preserves verification/file results without a UI SynchronizationContext. No Dispatcher is created. (mutant 10714, Survived)
- VerifiedUpdateSource.cs:125 -> Cancellation flows to the reader/Task.Run and repeated checks; isolating these guards needs deterministic scheduling between awaits. (mutant 10715, Survived)
- VerifiedUpdateSource.cs:144 -> IsPlainFileName already excludes rooted names and separators, so Path.Combine cannot escape the root. (mutant 10742, NoCoverage)
- VerifiedUpdateSource.cs:183 -> Internal diagnostic exception text is not pinned; tests check rejection type. (mutant 10765, Survived)
- VerifiedUpdateSource.cs:198 -> ConfigureAwait(false)->true preserves verification/file results without a UI SynchronizationContext. No Dispatcher is created. (mutant 10773, Survived)
- VerifiedUpdateSource.cs:201 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10774, NoCoverage)
- VerifiedUpdateSource.cs:201 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10775, NoCoverage)
- VerifiedUpdateSource.cs:201 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10776, NoCoverage)
- VerifiedUpdateSource.cs:202 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10777, NoCoverage)
- VerifiedUpdateSource.cs:203 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10778, NoCoverage)
- VerifiedUpdateSource.cs:205 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10779, NoCoverage)
- VerifiedUpdateSource.cs:205 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10780, NoCoverage)
- VerifiedUpdateSource.cs:205 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10781, NoCoverage)
- VerifiedUpdateSource.cs:207 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10783, NoCoverage)
- VerifiedUpdateSource.cs:208 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10786, NoCoverage)
- VerifiedUpdateSource.cs:208 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10787, NoCoverage)
- VerifiedUpdateSource.cs:208 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10788, NoCoverage)
- VerifiedUpdateSource.cs:208 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10789, NoCoverage)
- VerifiedUpdateSource.cs:208 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10790, NoCoverage)
- VerifiedUpdateSource.cs:208 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10791, NoCoverage)
- VerifiedUpdateSource.cs:211 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10794, NoCoverage)
- VerifiedUpdateSource.cs:213 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10796, NoCoverage)
- VerifiedUpdateSource.cs:215 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10797, NoCoverage)
- VerifiedUpdateSource.cs:216 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10798, NoCoverage)
- VerifiedUpdateSource.cs:216 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10799, NoCoverage)
- VerifiedUpdateSource.cs:216 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10800, NoCoverage)
- VerifiedUpdateSource.cs:217 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10801, NoCoverage)
- VerifiedUpdateSource.cs:218 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10802, NoCoverage)
- VerifiedUpdateSource.cs:219 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10803, NoCoverage)
- VerifiedUpdateSource.cs:221 -> Private static readonly HttpClient uses a concrete HttpClientHandler with no handler injection. Testing redirect/status/Content-Length needs a source seam or unsupported runtime field replacement; neither is used. (mutant 10804, NoCoverage)
- VerifiedUpdateSource.cs:233 -> ConfigureAwait(false)->true preserves verification/file results without a UI SynchronizationContext. No Dispatcher is created. (mutant 10816, Survived)

## Test candidates (not a claim of killed status)

Existing test coverage and new boundary/guard tests are not proof of mutation kills. Re-run Stryker before promoting these candidates to killed.

- BackupImportCoordinator.cs:30 -> mutant 6932 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupImportCoordinator.cs:36 -> mutant 6935 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupImportCoordinator.cs:37 -> mutant 6936 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupImportCoordinator.cs:40 -> mutant 6938 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupImportCoordinator.cs:41 -> mutant 6939 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupImportCoordinator.cs:41 -> mutant 6940 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupImportCoordinator.cs:43 -> mutant 6941 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupImportCoordinator.cs:45 -> mutant 6945 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupImportCoordinator.cs:47 -> mutant 6949 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupImportCoordinator.cs:49 -> mutant 6951 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupImportCoordinator.cs:52 -> mutant 6954 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupImportCoordinator.cs:52 -> mutant 6956 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupImportCoordinator.cs:52 -> mutant 6957 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupImportCoordinator.cs:53 -> mutant 6961 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupImportCoordinator.cs:55 -> mutant 6964 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupImportCoordinator.cs:56 -> mutant 6966 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupImportCoordinator.cs:59 -> mutant 6968 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupManifest.cs:56 -> mutant 6976 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupManifest.cs:57 -> mutant 6977 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupManifest.cs:76 -> mutant 6996 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupManifest.cs:78 -> mutant 7003 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupManifest.cs:109 -> mutant 7094 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupManifest.cs:116 -> mutant 7106 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupManifest.cs:127 -> mutant 7128 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupManifest.cs:149 -> mutant 7138 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupManifest.cs:151 -> mutant 7140 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupManifest.cs:151 -> mutant 7142 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupManifest.cs:173 -> mutant 7162 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupManifest.cs:173 -> mutant 7164 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupManifest.cs:188 -> mutant 7174 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:54 -> mutant 7202 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:62 -> mutant 7212 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:62 -> mutant 7213 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:63 -> mutant 7214 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:99 -> mutant 7237 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:102 -> mutant 7238 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:104 -> mutant 7242 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:105 -> mutant 7243 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:113 -> mutant 7246 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:113 -> mutant 7248 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:115 -> mutant 7249 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:115 -> mutant 7251 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:115 -> mutant 7252 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:118 -> mutant 7257 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:120 -> mutant 7258 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:120 -> mutant 7264 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:123 -> mutant 7268 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:128 -> mutant 7273 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:128 -> mutant 7275 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:128 -> mutant 7276 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:128 -> mutant 7277 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:128 -> mutant 7278 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:128 -> mutant 7279 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:128 -> mutant 7284 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:132 -> mutant 7290 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:132 -> mutant 7291 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:133 -> mutant 7292 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:133 -> mutant 7293 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:135 -> mutant 7298 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:138 -> mutant 7300 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:160 -> mutant 7316 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:175 -> mutant 7329 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:178 -> mutant 7342 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:182 -> mutant 7351 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:202 -> mutant 7380 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:204 -> mutant 7395 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:249 -> mutant 7430 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:253 -> mutant 7434 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:254 -> mutant 7436 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:257 -> mutant 7439 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:262 -> mutant 7443 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:262 -> mutant 7445 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:262 -> mutant 7446 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:263 -> mutant 7447 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:266 -> mutant 7450 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:299 -> mutant 7485 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:311 -> mutant 7491 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:311 -> mutant 7493 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:333 -> mutant 7508 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:351 -> mutant 7526 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:357 -> mutant 7530 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:362 -> mutant 7537 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:362 -> mutant 7539 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:381 -> mutant 7550 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:384 -> mutant 7553 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupReader.cs:390 -> mutant 7555 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:21 -> mutant 7564 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:22 -> mutant 7565 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:22 -> mutant 7571 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:22 -> mutant 7572 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:31 -> mutant 7577 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:31 -> mutant 7578 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:37 -> mutant 7589 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:49 -> mutant 7596 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:50 -> mutant 7597 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:50 -> mutant 7600 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:50 -> mutant 7603 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:60 -> mutant 7609 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:60 -> mutant 7615 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:60 -> mutant 7616 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:88 -> mutant 7640 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:89 -> mutant 7641 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:90 -> mutant 7642 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:91 -> mutant 7643 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:92 -> mutant 7644 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:93 -> mutant 7645 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:103 -> mutant 7648 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:107 -> mutant 7650 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:108 -> mutant 7651 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:108 -> mutant 7652 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:108 -> mutant 7653 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:108 -> mutant 7654 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:109 -> mutant 7655 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:109 -> mutant 7656 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:122 -> mutant 7664 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- BackupWriter.cs:124 -> mutant 7667 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- VerifiedUpdateSource.cs:111 -> mutant 10708 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- VerifiedUpdateSource.cs:131 -> mutant 10722 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- VerifiedUpdateSource.cs:131 -> mutant 10723 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- VerifiedUpdateSource.cs:133 -> mutant 10733 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- VerifiedUpdateSource.cs:194 -> mutant 10770 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- VerifiedUpdateSource.cs:228 -> mutant 10810 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- VerifiedUpdateSource.cs:231 -> mutant 10813 (Survived); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.
- VerifiedUpdateSource.cs:238 -> mutant 10819 (NoCoverage); candidate exercised by new tests or the requested existing suite, pending a fresh Stryker result.

- BackupImportCoordinator.cs:27 -> Test candidate: supplied portable reader/writer and import delegate are explicitly exercised; pending Stryker rerun. (mutant 6929, NoCoverage)
- BackupImportCoordinator.cs:28 -> Test candidate: supplied portable reader/writer and import delegate are explicitly exercised; pending Stryker rerun. (mutant 6930, NoCoverage)
- BackupImportCoordinator.cs:29 -> Custom write/import delegates and portable reader/writer are explicitly exercised; pending Stryker rerun. (mutant 6931, NoCoverage)
- BackupImportCoordinator.cs:31 -> Test candidate: supplied portable reader/writer and import delegate are explicitly exercised; pending Stryker rerun. (mutant 6933, NoCoverage)

## Validation

Final required Release command passed: 433 passed, 0 failed, 0 skipped (31 seconds).
The new files contain 78 cases: BackupMutationTests 51, VerifiedUpdateSourceMutationTests 27.
Confirmed via list-tests that the final DLL contains the ACL, PBKDF2, exact-manifest, reprotected-signature, and injected-coordinator cases.
Build emitted only pre-existing xUnit analyzer warnings in other test files; no warnings in the two new files.
No source defect was observed by the requested suite.

Command:

dotnet test tests/Yrk.PdfStudio.Core.Tests -c Release -o "D:/Software Project/YRK-PDF/tests/bin/codex5" --filter "FullyQualifiedName~BackupMutationTests|FullyQualifiedName~VerifiedUpdateSourceMutationTests|FullyQualifiedName~BackupTests|FullyQualifiedName~BackupReaderChecksTests|FullyQualifiedName~BackupImportTests|FullyQualifiedName~VerifiedUpdateSourceTests"

An earlier compile overlapped test edits and produced a stale DLL; its 419-case result is superseded by the final rebuilt DLL and 433-case run.

## รอบ 3

Baseline: `Yrk.PdfStudio.Core.Tests/StrykerOutput/2569-11-25.15-15-35/reports/mutation-report.json`; only Survived/NoCoverage were considered. All additional tests are in `BackupCoordinatorMutationTests.cs`; no src or existing tests are edited, and the new tests use no WPF/Dispatcher.

Added coverage: injected safety writes (absent, HeaderBytes+TagBytes+22, +23, MaxBackupFileBytes, MaxBackupFileBytes+1, authenticated valid files), exact safety errors/flag/import counts, canonical unique names, data files/junctions, Backups junctions before/after the write, and a protector callback that creates a junction during the default writer's export. The last case asserts the outside directory stays empty, distinguishing checkDestinationLinks=false even when the coordinator later rejects the link. Added writer/reader reparse and settings-selection cases, portable signature limits after Unprotect, individual Windows ZIP special-file attributes, and update rejection cause types/messages with deletion/cache assertions.

Remaining skips / limits (line numbers and IDs refer to this baseline):

- BackupImportCoordinator L40/L48/L50/L55 (6938, 6950, 6952, 6965): cases now exercise the link paths, but several checks overlap Sources/writer/Inspect. Removing one may retain identical observable rejection. Isolating the post-check from Inspect's strict link check requires a filesystem race; no timing-dependent test is added.
- BackupImportCoordinator L52-53 (6953, 6955, 6958-6960, 6962-6963): all requested boundaries are tested, including exactly MaxBackupFileBytes. Files at the tiny boundary cannot contain a valid manifest ZIP; malformed files and oversized files are independently rejected by Inspect/ReadBounded. These cases do not imply each redundant guard mutant is killed.
- BackupWriter L21/L32/L122 (7564, 7579, 7664): reparse roots/folders are tested; CheckNoLinks/CheckPath/ReadBounded repeat some checks, so individual deletions can remain behaviorally equivalent.
- BackupWriter L50 (7602, 7603): reaching exactly the total content limit still fails the subsequent manifest-inclusive total check. The oversized post-Unprotect case targets 7597 independently of the total limit.
- BackupWriter L60 (7612, 7614): at most 1024 bounded canonical paths and a 128-character app version cannot produce a 1 MiB writer-generated manifest. Hitting an exact 64 MiB content-plus-manifest boundary additionally depends on generated timestamp/serialized size; no clock seam exists. Existing tests cover exceeding the total including the manifest.
- BackupWriter L66/L69 (7621, 7623-7626): ZIP input including manifest is bounded around 65 MiB, below the 80 MiB encrypted-file cap; ZIP overhead cannot bridge that gap at 1024 entries. The checked allocation cannot overflow under those earlier bounds. No reflection/state mutation is used to bypass the bounds.
- BackupReader L27/L64 (7193, 7215): MemoryStreams are only read, so writable=true has no observable consequence.
- BackupReader L56/L61/L123/L124/L148 (7204, 7211, 7268-7270, 7304, 7306-7307): file-path, archive, and byte-bound guards overlap downstream directory creation, ZIP, and AES validation. The new empty-archive/data-file case isolates one L56 alternative; other equivalent guards remain. Checked casts cannot overflow after the directory bounds equality.
- BackupReader L62 (7212-7213): random staging prefix/GUID changes do not affect import or cleanup behavior; no exact random staging-name contract is asserted.
- BackupReader L93/L99/L102 (7231, 7237-7240): cleanup/ACL cases already exist. preserveInheritance on a fresh DirectorySecurity object has no inherited rules to preserve; reliable failure during OS staging creation requires OS fault injection.
- BackupReader L205 (7399): All-to-Any permits mixed hexadecimal/non-hexadecimal hashes through that guard, but Convert.FromHexString subsequently rejects them; FormatException is normalized by IsInputError to the same public InvalidDataException.
- BackupReader L262/L275/L282/L286/L299/L320/L362/L390 (7444, 7446, 7457, 7467, 7470, 7485, 7501-7502, 7537, 7539, 7555): some destination checks repeat later checks or name/format constraints; exact merged-shape JSON limits and certificate-private-key versus canonical raw certificate constraints require independent constructible fixtures. No production seams or unsafe state manipulation are added to force these branches. L249/L254 (7430, 7436) now have explicit parent-file/sidecar-directory Prepare rejection cases; kills remain pending measurement.
- VerifiedUpdateSource L125 (10715): invalid signatures now assert SignatureMismatch specifically. Cancellation after the Task.Run verification but before its next line has no deterministic synchronization seam; pre-canceled tokens cover the explicit entry guards.
- VerifiedUpdateSource L144 (10742, OutsidePackages): IsPlainFileName rejects rooted paths, separators, traversal, and invalid characters before Path.Combine. A valid single file name under an absolute normalized root cannot escape that root; this catch is defensive and no input bypass is manufactured.
- VerifiedUpdateSource L31/L198/L201-221 (10663-10664, 10773-10804): DownloadSignature uses a private static real HttpClient and no injectable handler. Per request, real HTTPS/redirect tests are skipped; the local signature/stream tests remain in the existing suite.
- VerifiedUpdateSource L228 (10810): removing the seekable Length precheck still fails the bounded read with the same OversizedSignature error; stream bounds are already tested.
- ZeroMemory/Clear and ConfigureAwait mutants throughout these files remain skipped as requested. No private-buffer/unsafe memory inspection or synchronization-context assertions are added.

The current `stryker-config.app.json` test-case-filter does **not** include `BackupCoordinatorMutationTests`. A future scoring run must include that class explicitly; this round does not edit configuration. Passing dotnet test alone does not establish >=80%, and no new mutation score is claimed.

Validation: **467 passed, 0 failed, 0 skipped**, including **34 new cases**, in 32 seconds. No source behavior defect was observed by these tests.

Build limitation: ordinary analyzer-enabled compilation was stopped after prolonged CPU-active runs without compiler diagnostics or test execution. A diagnostic `dotnet build ... -p:RunAnalyzers=false` completed in 8 seconds. The exact requested test command below then passed with the temporary process environment variable `RunAnalyzers=false`; the prior environment value was restored in `finally`. No project/analyzer configuration was edited. This validates the compiled tests, but does **not** claim a completed analyzer-enabled build.

```text
dotnet test tests/Yrk.PdfStudio.Core.Tests -c Release -o "D:/Software Project/YRK-PDF/tests/bin/codex5" --filter "FullyQualifiedName~BackupCoordinatorMutationTests|FullyQualifiedName~BackupMutationTests|FullyQualifiedName~VerifiedUpdateSourceMutationTests|FullyQualifiedName~BackupTests|FullyQualifiedName~BackupReaderChecksTests|FullyQualifiedName~BackupImportTests|FullyQualifiedName~VerifiedUpdateSourceTests"
```

## สรุปผลสุดท้าย (รันจริงด้วย Stryker.NET 5.1.0)

Core (`stryker-config.json`): UpdateSignature.cs 25/26 = 96%, CosCrypt.cs 198/208 = 95%.
- UpdateSignature L65, CosCrypt L59/L265: ข้อความของ exception (ไม่ใช่พฤติกรรม)
- CosCrypt L74 (`>127`→`>=127`), L278 (`>32`→`>=32`): ที่ค่าขอบผลลัพธ์เหมือนเดิม (equivalent)
- CosCrypt L234/L235/L279 (`>>` → `>>>`): ใช้เฉพาะ byte ต่ำหลังตัดด้วย `(byte)` จึงเท่ากัน (equivalent)

App (`stryker-config.app.json`, ตัวกรองเทสต์ไม่รวม collection "WPF Application"): BackupManifest 90%, BackupReader 79%, BackupWriter 78%, BackupImportCoordinator 71%, VerifiedUpdateSource 69%. ตัวที่ยังรอดแบ่งเป็นกลุ่มดังนี้
- ล้างหน่วยความจำ/ลบ staging (`ZeroMemory`, `Clear`, `Directory.Delete` ฯลฯ): ตรวจจากภายนอกไม่ได้ (Reader 27, Writer 10, Manifest 5)
- `ConfigureAwait(false→true)` (VerifiedUpdateSource 12): ไม่มีผลต่อพฤติกรรมในเทสต์ (ไม่มี SynchronizationContext)
- รั้วซ้ำซ้อน (defence in depth) ที่มีอีกชั้นตรวจเรื่องเดียวกันอยู่แล้ว เช่น `CheckNoLinks` ซ้ำใน Coordinator/Writer/Reader, `RequireAllowedAsset` ซ้ำ, `Inspect(checkLinks:true)` หลังตรวจขนาดไฟล์สำรอง: ชั้นแรกถูกลบแล้วชั้นสองยังปฏิเสธด้วยข้อผิดพลาดเดิม (Coordinator L40/L50/L52/L53/L55 ทั้ง 10 ตัวอยู่ในกลุ่มนี้)
- `VerifiedUpdateSource.DownloadSignature` (L201-221, 20 ตัว): ใช้ `HttpClient` แบบ static จริง ไม่มี seam จึงทดสอบ redirect/ขนาด/สถานะ HTTP ไม่ได้หากไม่แก้ src; ตามกติกาไม่แก้ src เพื่อเพิ่มคะแนน (เสนอทำ seam ในขั้นอื่นถ้า Ken ต้องการ)
- ข้อความ exception และเงื่อนไขขอบที่ผลเหมือนเดิม: จดรายตัวไว้ในรอบ 1-3 ข้างต้น
