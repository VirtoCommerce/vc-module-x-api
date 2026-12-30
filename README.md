# Virto Commerce Experience API (xApi) Module

[![CI status](https://github.com/VirtoCommerce/vc-module-x-api/workflows/Module%20CI/badge.svg?branch=dev)](https://github.com/VirtoCommerce/vc-module-x-api/actions?query=workflow%3A"Module+CI") [![Quality gate](https://sonarcloud.io/api/project_badges/measure?project=VirtoCommerce_vc-module-x-api&metric=alert_status&branch=dev)](https://sonarcloud.io/dashboard?id=VirtoCommerce_vc-module-x-api) [![Reliability rating](https://sonarcloud.io/api/project_badges/measure?project=VirtoCommerce_vc-module-x-api&metric=reliability_rating&branch=dev)](https://sonarcloud.io/dashboard?id=VirtoCommerce_vc-module-x-api) [![Security rating](https://sonarcloud.io/api/project_badges/measure?project=VirtoCommerce_vc-module-x-api&metric=security_rating&branch=dev)](https://sonarcloud.io/dashboard?id=VirtoCommerce_vc-module-x-api) [![Sqale rating](https://sonarcloud.io/api/project_badges/measure?project=VirtoCommerce_vc-module-x-api&metric=sqale_rating&branch=dev)](https://sonarcloud.io/dashboard?id=VirtoCommerce_vc-module-x-api)

The Experience API (xAPI) module is the core business API component, central to handling general API functions and integrations within the VirtoCommerce platform. As part of our transition to a more composable architecture, the XAPI module is designed to provide a robust and flexible foundation for business GraphQL / API interactions, ensuring seamless integration and efficient API management.

## Architecture
The primary function of the Experience API (xAPI) module is to isolate high-performance ecommerce business logic from client applications and data providers. This approach involves the following architectural components:

* **Client Applications**: Front-end interfaces, such as web or mobile applications, interact with the xAPI to request and manipulate ecommerce data.
* **xAPI Modules**: Acts as an intermediary layer that encapsulates and exposes business logic through a set of well-defined APIs. It ensures that the business rules and processes are consistently applied across different clients.
* **Data Providers**: Backend systems, including databases and third-party services, supply the necessary data to the xAPI. The module manages data retrieval, aggregation, and transformation, ensuring optimal performance and scalability.
  
By decoupling business logic from client applications and data sources, the xAPI module promotes a modular architecture that enhances maintainability, scalability, and flexibility. This design allows developers to update or replace components independently without disrupting the overall system, fostering a more resilient and adaptable ecommerce platform.

## Key Features
- [xAPI](https://docs.virtocommerce.org/platform/developer-guide/GraphQL-Storefront-API-Reference-xAPI/): Core business API module.
- [xCatalog](https://docs.virtocommerce.org/platform/developer-guide/GraphQL-Storefront-API-Reference-xAPI/Catalog/overview/): Manages catalog-related operations.
- [xCart](https://docs.virtocommerce.org/platform/developer-guide/GraphQL-Storefront-API-Reference-xAPI/Cart/overview/): Handles cart-related functionalities.
- [xOrders](https://docs.virtocommerce.org/platform/developer-guide/GraphQL-Storefront-API-Reference-xAPI/Order/overview/): Manages order processing.
- [xProfile](https://docs.virtocommerce.org/platform/developer-guide/GraphQL-Storefront-API-Reference-xAPI/Profile/overview/): Handles My Customer and My Organization functionalities.
and more ...

## Modularity
To better support the growing business API with GraphQL, we are transitioning from a single VirtoCommerce.ExperienceApi module to a more composable architecture consisting of multiple new modules. This change aims to simplify business API development and the release cycle. 

At this moment, The following new modules provide common XAPI functionality that is used from the Virto Commerce Frontend:
* VirtoCommerce.Xapi: Core business API module.
* VirtoCommerce.XCart: Handles cart-related functionalities.
* VirtoCommerce.XCatalog: Manages catalog-related operations.
* VirtoCommerce.XCMS: Content management system integration.
* VirtoCommerce.XOrder: Manages order processing.
* VirtoCommerce.ProfileExperienceApiModule
* VirtoCommerce.PushMessages
* VirtoCommerce.Quote

Other modules that add additional Xapi Scenarios:
* VirtoCommerce.Contracts
* VirtoCommerce.MarketingExperienceApi
* VirtoCommerce.Quote
* VirtoCommerce.CustomerReviews
* VirtoCommerce.Skyflow
* VirtoCommerce.TaskManagement
* VirtoCommerce.FileExperienceApi
* VirtoCommerce.WhiteLabeling

## Playground and schema introspection
The playground (GraphiQL, `/ui/graphiql`) and schema introspection are configured in the `VirtoCommerce:GraphQLPlayground` section:

| Key | Default | Description |
|---|---|---|
| `Enable` | `true` in the platform's `appsettings.json`; `false` in `appsettings.Production.json` since platform 3.1108.0 | `false` switches off the playground and introspection for everybody, administrators included. |
| `RequireAuthorization` | `false` | `true` leaves them to administrators and users with the `platform:developer-tools:access` permission. Customers are refused unless API access for customers is allowed. |

`RequireAuthorization` does not switch the playground on: `Enable` has to be `true` too. In Production, where it is `false` by default, set both.

With `RequireAuthorization` on:
* `/ui/graphiql` redirects an anonymous browser to sign in, answers 401 to any other client without credentials and 403 to a signed-in user without access. Before platform 3.1115.0 such a user is redirected to the access-denied path instead of 403; access is refused either way.
* A request with `__schema` or `__type` is rejected with the `NO_INTROSPECTION` error code. `__typename` and all other queries and mutations work as before.
* Validation errors do not suggest existing type, field and argument names, for any user.
* A user signed in to the back office can load the schema in the playground. Operations still ignore the authentication types listed in `VirtoCommerce:GraphQL:ForbiddenAuthenticationTypes`, so to run them as a user, add a bearer token in the headers editor.
* Tools that read the schema, such as the GraphQL code generator of the Virto Commerce Frontend, have to send credentials of an account with access.

The option is read at startup. REST API documentation has its own option, `VirtoCommerce:Swagger:RequireAuthorization`.

## Captcha for anonymous mutations
A field that anyone can call and that sends an e-mail or creates an account can ask for a captcha. Call `RequireCaptcha` after the resolver is set:

```csharp
_ = schema.Mutation.AddField(FieldBuilder<object, bool>.Create("sendCallbackRequest", typeof(BooleanGraphType))
    .Argument<NonNullGraphType<InputCallbackRequestType>>("command")
    .ResolveAsync(async context => await SendAsync(context))
    .FieldType
    .RequireCaptcha(storeIdPath: "command.storeId", subjectPath: "command.email"));
```

* The operation is the field name. Without the Captcha module the field works as before; with it, the field is protected unless an administrator adds its name to `Captcha.ExcludedOperations`.
* `storeIdPath` names the store whose captcha settings apply. If the request leaves it empty, the strictest settings among the stores apply.
* `subjectPath` is the login or e-mail the operation is about: requests are counted for it. Name the address that receives the message.
* The client sends the token in the `X-Captcha-Token` header. A refusal is an error with `extensions.captcha` (`code`, `provider`, `siteKey`, `action`).
* When every root field is refused, the response is 403 (503 if the captcha provider is down) with the `X-Captcha-Result` header. A batched request keeps 200 and gets the header only.

## Request Telemetry
Each GraphQL request is recorded on the ASP.NET Core server activity, which any configured OpenTelemetry exporter (Application Insights, OTLP) picks up:
* Display name and `http.route`: `{method} graphql/{operation name}`, or `{method} graphql` when the operation has no name or cannot be determined (an unknown operation name, a document that does not parse).
* `graphql.operation.name`, `graphql.operation.type` (`query`, `mutation`, `subscription`) and `graphql.operation.root_fields` (the root fields the operation selects, aliases ignored, `@skip`/`@include` not evaluated) are taken from the parsed document, also when validation fails.
* `graphql.request.operation_name` keeps the operation name the client sent, only when the operation cannot be determined from the document.
* A batched request is described as a whole: names, types and root fields of all its operations (sorted, comma-separated) and `graphql.batch.size`.
* `graphql.error.codes` lists the error codes of a failed request.

A query whose root fields are all introspection meta-fields (`__schema`, `__type`, `__typename`) and that has no errors is not enriched, so with the Application Insights module installed the plain `/graphql` request is not exported. Every other request that reaches execution is exported, whatever operation name the client sends. Requests rejected before execution (a body that cannot be read, an unsupported content type) are not enriched and are not exported, as before.

## Documentation

* [Experience API Documentation](https://docs.virtocommerce.org/platform/developer-guide/GraphQL-Storefront-API-Reference-xAPI/)
* [Getting started](https://docs.virtocommerce.org/platform/developer-guide/GraphQL-Storefront-API-Reference-xAPI/getting-started/)
* [How to use GraphiQL](https://docs.virtocommerce.org/platform/developer-guide/GraphQL-Storefront-API-Reference-xAPI/graphiql/)
* [How to use Postman](https://docs.virtocommerce.org/platform/developer-guide/GraphQL-Storefront-API-Reference-xAPI/postman/)
* [How to extend](https://docs.virtocommerce.org/platform/developer-guide/GraphQL-Storefront-API-Reference-xAPI/x-api-extensions/)
* [Virto Commerce Frontend architecture](https://docs.virtocommerce.org/storefront/developer-guide/architecture/)

## References

* [Deployment](https://docs.virtocommerce.org/platform/developer-guide/Tutorials-and-How-tos/Tutorials/deploy-module-from-source-code/)
* [Installation](https://docs.virtocommerce.org/platform/user-guide/modules-installation/)
* [Home](https://virtocommerce.com)
* [Community](https://www.virtocommerce.org)
* [Download latest release](https://github.com/VirtoCommerce/vc-module-inventory/releases/latest)

## License
Copyright (c) Virto Solutions LTD.  All rights reserved.

Licensed under the Virto Commerce Open Software License (the "License"); you
may not use this file except in compliance with the License. You may
obtain a copy of the License at http://virtocommerce.com/opensourcelicense

Unless required by applicable law or agreed to in writing, software
distributed under the License is distributed on an "AS IS" BASIS,
WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or
implied.
