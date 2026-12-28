using Vogen;

// Value objects convert to their primitive in JSON and through TypeConverter (route and query binding).
// EF Core conversion is declared in Data, so the domain knows nothing of it.
[assembly: VogenDefaults(conversions: Conversions.SystemTextJson | Conversions.TypeConverter)]
