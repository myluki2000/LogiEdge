namespace LogiEdge.Shared.Utility
{
    /// <summary>
    /// String helpers shared by the LogiEdge services and UI projects.
    /// </summary>
    public static class StringExtensions
    {
        /// <summary>
        /// Normalizes an optional string: returns <c>null</c> when <paramref name="value"/> is
        /// <c>null</c>, empty, or consists only of white-space characters; otherwise returns the
        /// value with leading and trailing white space removed.
        /// </summary>
        /// <param name="value">The string to normalize; may be <c>null</c>.</param>
        /// <returns>The trimmed string, or <c>null</c> if it holds no meaningful text.</returns>
        public static string? NullIfEmpty(this string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
