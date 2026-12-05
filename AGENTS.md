# Repository instructions

- Never grant `InternalsVisibleTo` to a production assembly. Do not use friend access to share implementation code between production projects.
- Keep reusable utilities in `NuStreamDocs.Common` and make their supported contracts public there. For code that should remain internal but needs to be compiled into more than one production assembly, use an explicit MSBuild `Compile Include` within this repository. Use a public contract for state or type identity that must cross an assembly boundary.
- Test and benchmark assemblies are not production assemblies. They may receive `InternalsVisibleTo` for their test and benchmark code.
