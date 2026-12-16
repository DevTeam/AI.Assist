A build writes a map of the code — signatures, locations, dependencies, file cards — and an agent
reads that map instead of listing folders and loading whole files.

The map holds declarations, not bodies: an entry says where a member is, what its comment says it
does and what it touches, so the reader opens exactly one file at exactly one line.

An XML comment is not copied into the map as markup. Its summary, parameters, result, exceptions and
remarks become one description, `<inheritdoc/>` is resolved to the member it inherits from, and a
`<see cref="..."/>` becomes an edge to the declaration it names — a link, not prose a model has to
resolve by search.
