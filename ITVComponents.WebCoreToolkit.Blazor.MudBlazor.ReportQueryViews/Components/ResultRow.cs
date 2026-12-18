// The rows of an ad hoc result under one name: Razor puts generic arguments like T="IReadOnlyDictionary<string, object?>"
// outside a nullable context (CS8669), an alias carries the annotation with it.
global using ResultRow = System.Collections.Generic.IReadOnlyDictionary<string, object?>;
