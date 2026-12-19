A build writes a map of the code — signatures, locations, dependencies, file cards — and an agent
reads that map instead of listing folders and loading whole files.

One extractor writes it, and four things run that extractor or answer from it: an MSBuild task of your
own build, a source generator of the compiler, the `ai-assist` command, and an MCP server that answers
from a compilation. They produce the same bytes, so a project may use one, several or all of them, and
each is described below in the same shape.
