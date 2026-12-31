# ADR-50. Keep accepted proofs for the next build of the same user

Accepted for 1.1.3 ([issue 378](https://github.com/simon-ai-labs/selvage/issues/378), [issue 380](https://github.com/simon-ai-labs/selvage/issues/380)).

`selvage.proofs.json` ([ADR-43](ADR-43-proof-digests.md)) says which proof file was accepted, not what Lean said. It is written by builds and committed. A proof that the verification of edits has made belongs neither into the project nor into that file, but the build after it should not prove the same again.

## Decision

1. **Where.** `<home>/proof-store`, `~/.selvage` unless `SELVAGE_HOME` names another directory, one file per proof. It can be deleted at any time; then Lean proves again. It is never committed or shipped.
2. **Who writes.** The verification of edits and a build of an optimised form. An entry is made only from the original report of the ordinary call of Lean, and only if this report shows exactly the theorem, the hash of the proof file and allowed axioms, and says about preconditions at calls ([ADR-46](ADR-46-call-preconditions.md)) and other threads ([ADR-47](ADR-47-other-threads.md)) what this proof file has to say. The report of the faster call of [ADR-51](ADR-51-lean-for-edits.md) is never stored. Where the proofs rest on the compiled library of the machine ([ADR-55](ADR-55-one-library-for-the-machine.md)), the verification of edits compares it again before it stores anything, as a build does before it proves; if it differs, nothing is stored.
3. **Who reads.** The verification of edits, and a build whose every DLL is the optimised form of a build without `Optimize`, such as Debug, with `SelvageReuseProofs` not `false` and without a second kernel. Release, `accept`, `check`, `publish` and `pack` prove or decide as before. The decision checks this again and refuses such evidence elsewhere (`SEL4017`).
4. **The key is only a candidate.** It is the hash of the proof digest with the versions of Selvage and Lean, the library and the lock. After it is found, everything is compared anew: the schema, the seal, the context, the theorem and the two hashes of the proof file that this build has just generated from its own assembly, and the report itself. Then the decision reads the report like that of a fresh proof.
5. **The seal** is an HMAC-SHA256 with a random key that is made once in a directory of its own, closed to other users. A changed, truncated, copied or renamed entry is refused, named in one warning per run (`SEL1105`) and deleted. Lean then proves the rule as if nothing had been there.
6. **The search is not repeated** if the entry was made on the same .NET runtime: the proof file is the same to the byte, so the compiled method and its contract are the same. Otherwise the DLL is run as before. A rule with examples always runs them. If `selvage.proofs.json` names the proof as well, a build keeps it for that line and says so; the store then only saves the search.
7. **Atomic.** An entry is written beside its place and renamed. The key is a directory with its content that is renamed, so of two processes that begin together one wins and both use its key. Readers see a whole entry or none.
8. **Size.** 64 MB. The entries that were written longest ago go first. `selvage live purge` empties it.
9. **The evidence names it.** A kept proof has `freshProof=false`, `provenIn=local proof store` and, in `provenFor`, the assembly it was made for. The build says how many proofs came from it.

## What it does not protect from

A program of the same user can read the key and seal what it likes. It can also change the tool, the library or the evidence of a build. For this reason nothing that is delivered rests on the store. Another user, a copied directory and an accident are what the seal is for.
