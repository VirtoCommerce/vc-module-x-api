namespace VirtoCommerce.Xapi.Core.Models
{
    public class GraphQLPlaygroundOptions
    {
        /// <summary>
        /// Enable (default) or disable the playground and schema introspection for everybody.
        /// </summary>
        public bool Enable { get; set; } = true;

        /// <summary>
        /// Require the default authorization policy and the platform:developer-tools:access permission
        /// for the playground page (disabled by default). Schema introspection stays available to everybody.
        /// </summary>
        public bool RequireAuthorization { get; set; }
    }
}
