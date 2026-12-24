using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GraphQL;
using GraphQL.DI;
using GraphQL.Validation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using VirtoCommerce.Xapi.Core.Infrastructure;
using VirtoCommerce.Xapi.Core.Infrastructure.Validation;
using VirtoCommerce.Xapi.Core.Models;
using ServiceLifetime = GraphQL.DI.ServiceLifetime;

namespace VirtoCommerce.Xapi.Core.Extensions
{
    public static class GraphQLBuilderExtensions
    {
        public static IGraphQLBuilder ReplaceValidationRule<TOldRule, TNewRule>(this IGraphQLBuilder builder)
            where TOldRule : class, IValidationRule
            where TNewRule : class, IValidationRule
        {
            var coreRules = DocumentValidator.CoreRules as List<IValidationRule>;
            var oldRuleType = typeof(TOldRule);
            var oldRule = coreRules?.FirstOrDefault(x => x.GetType() == oldRuleType);

            if (oldRule != null)
            {
                coreRules.Remove(oldRule);
                builder.AddValidationRule<TNewRule>();
            }

            return builder;
        }

        /// <summary>
        /// Rejects schema introspection of users without access to Developer Tools
        /// when VirtoCommerce:GraphQLPlayground:RequireAuthorization is on.
        /// </summary>
        public static IGraphQLBuilder AddIntrospectionAuthorization(this IGraphQLBuilder builder, IConfiguration configuration)
        {
            // Whatever the Enable key says: introspection is allowed when the key is missing
            if (configuration.GetValue<bool>($"{ModuleConstants.ConfigKeys.GraphQlPlayground}:{nameof(GraphQLPlaygroundOptions.RequireAuthorization)}"))
            {
                // Also for cached documents: another user's request could have put the document into the cache
                builder.AddValidationRule<IntrospectionAuthorizationRule>(true);
            }

            return builder;
        }

        public static IGraphQLBuilder AddCustomValidationRule<TRule>(this IGraphQLBuilder builder)
            where TRule : class, IValidationRule
        {
            builder.Services.Register<IValidationRule, TRule>(ServiceLifetime.Singleton);

            return builder;
        }

        public static IGraphQLBuilder AddCustomValidationRule(this IGraphQLBuilder builder, Type ruleType)
        {
            builder.Services.Register(typeof(IValidationRule), ruleType);

            return builder;
        }

        public static IGraphQLBuilder AddSchema(this IGraphQLBuilder builder, IServiceCollection services, Type assemblyMarker)
        {
            return builder.AddSchema(services, assemblyMarker, configureMediatR: null);
        }

        public static IGraphQLBuilder AddSchema(this IGraphQLBuilder builder, IServiceCollection services, Type assemblyMarker, Action<MediatRServiceConfiguration> configureMediatR)
        {
            builder.AddGraphTypes(assemblyMarker.Assembly);
            builder.AddOptionalGraphTypes(assemblyMarker);
            services.AddMediatR(configuration =>
            {
                configuration.RegisterServicesFromAssembly(assemblyMarker.Assembly);
                configureMediatR?.Invoke(configuration);
            });
            services.AddAutoMapper(assemblyMarker);
            services.AddSchemaBuilders(assemblyMarker);

            return builder;
        }

        public static IGraphQLBuilder AddSchema(this IGraphQLBuilder builder, IServiceCollection services, Type coreAssemblyMarker, Type dataAssemblyMarker)
        {
            return builder.AddSchema(services, coreAssemblyMarker, dataAssemblyMarker, configureMediatR: null);
        }

        public static IGraphQLBuilder AddSchema(this IGraphQLBuilder builder, IServiceCollection services, Type coreAssemblyMarker, Type dataAssemblyMarker, Action<MediatRServiceConfiguration> configureMediatR)
        {
            builder.AddGraphTypes(coreAssemblyMarker.Assembly);
            builder.AddOptionalGraphTypes(coreAssemblyMarker);
            services.AddMediatR(configuration =>
            {
                configuration.RegisterServicesFromAssemblies(coreAssemblyMarker.Assembly, dataAssemblyMarker.Assembly);
                configureMediatR?.Invoke(configuration);
            });
            services.AddAutoMapper(coreAssemblyMarker, dataAssemblyMarker);
            services.AddSchemaBuilders(dataAssemblyMarker);

            return builder;
        }

        public static void AddOptionalGraphTypes(this IGraphQLBuilder builder, Type assemblyType)
        {
            var dependencyNames = assemblyType.GetCustomAttributes<OptionalGraphQlTypesContainerAttribute>()
                .Select(x => x.DependencyName)
                .Where(x => x != null)
                .ToArray();

            if (dependencyNames.Length > 0)
            {
                var loadedAssemblies = AppDomain.CurrentDomain.GetAssemblies();

                foreach (var dependencyName in dependencyNames)
                {
                    var targetAssembly = loadedAssemblies.FirstOrDefault(x => x.GetName().Name.Equals(dependencyName, StringComparison.OrdinalIgnoreCase));

                    if (targetAssembly != null)
                    {
                        builder.AddGraphTypes(targetAssembly);
                    }
                }
            }
        }

        public static IGraphQLBuilder AddGraphTypeHook<THook>(this IGraphQLBuilder builder) where THook : class, IGraphTypeHook
        {
            builder.Services.Register<IGraphTypeHook, THook>(ServiceLifetime.Transient);

            return builder;
        }

        public static IGraphQLBuilder AddGraphTypeHook(this IGraphQLBuilder builder, Type graphTypeHook)
        {
            builder.Services.Register(typeof(IGraphTypeHook), graphTypeHook, ServiceLifetime.Transient);

            return builder;
        }
    }
}
