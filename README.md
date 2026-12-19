# TqkLibrary.Asp.ToolKit

Small, independent building blocks for ASP.NET Core applications. Vietnamese: [README-vi.md](README-vi.md) (full guide).

## Packages

| Package | Description |
| --- | --- |
| [Caching](src/TqkLibrary.Asp.ToolKit.Caching/README.md) [![NuGet](https://img.shields.io/nuget/v/TqkLibrary.Asp.ToolKit.Caching.svg)](https://www.nuget.org/packages/TqkLibrary.Asp.ToolKit.Caching) | In-process stale-while-refresh caches with group-based invalidation, optional cross-process invalidation. |
| [Auth.Web](src/TqkLibrary.Asp.ToolKit.Auth.Web/README.md) [![NuGet](https://img.shields.io/nuget/v/TqkLibrary.Asp.ToolKit.Auth.Web.svg)](https://www.nuget.org/packages/TqkLibrary.Asp.ToolKit.Auth.Web) | Web front end (BFF) sign-in against a separate API; the opaque API session token kept in the encrypted auth cookie. |
| [Auth.Api](src/TqkLibrary.Asp.ToolKit.Auth.Api/README.md) [![NuGet](https://img.shields.io/nuget/v/TqkLibrary.Asp.ToolKit.Auth.Api.svg)](https://www.nuget.org/packages/TqkLibrary.Asp.ToolKit.Auth.Api) | API side: opaque non-rotating session tokens, per-request session check with a short cache, throttled sliding expiry. |
| [Queue](src/TqkLibrary.Asp.ToolKit.Queue/README.md) [![NuGet](https://img.shields.io/nuget/v/TqkLibrary.Asp.ToolKit.Queue.svg)](https://www.nuget.org/packages/TqkLibrary.Asp.ToolKit.Queue) | In-process dispatch queue with admission policies, fair scheduling and awaitable tickets. |
| [Integration](src/TqkLibrary.Asp.ToolKit.Integration/README.md) [![NuGet](https://img.shields.io/nuget/v/TqkLibrary.Asp.ToolKit.Integration.svg)](https://www.nuget.org/packages/TqkLibrary.Asp.ToolKit.Integration) | Typed HttpClient factory, download/post helpers, cookie persistence and `ApiBase` / `ExecuteApiAsync<T>` clients for the API envelope. |
| [Contracts](src/TqkLibrary.Asp.ToolKit.Contracts/README.md) [![NuGet](https://img.shields.io/nuget/v/TqkLibrary.Asp.ToolKit.Contracts.svg)](https://www.nuget.org/packages/TqkLibrary.Asp.ToolKit.Contracts) | HTTP contract interfaces shared by controllers and clients: `ApiRoute`, `ApiGet`..., `ApiFrom*` attributes and binding rules (no ASP.NET Core dependency). |
| [Http](src/TqkLibrary.Asp.ToolKit.Http/README.md) [![NuGet](https://img.shields.io/nuget/v/TqkLibrary.Asp.ToolKit.Http.svg)](https://www.nuget.org/packages/TqkLibrary.Asp.ToolKit.Http) | HTTP API client: `BaseApi` / `RequestBuilder`, `ExecuteApiAsync<T>` envelope unwrap, `ApiException` with the parsed error, batch requests. |
| [Http.AspNetCore](src/TqkLibrary.Asp.ToolKit.Http.AspNetCore/README.md) [![NuGet](https://img.shields.io/nuget/v/TqkLibrary.Asp.ToolKit.Http.AspNetCore.svg)](https://www.nuget.org/packages/TqkLibrary.Asp.ToolKit.Http.AspNetCore) | Server side of contracts and batch: `AddApiContracts()` maps contract interfaces onto controllers, `UseTqkBatch()` multipart/mixed batch endpoint with streamed items. |
| [ViewModels](src/TqkLibrary.Asp.ToolKit.ViewModels/README.md) [![NuGet](https://img.shields.io/nuget/v/TqkLibrary.Asp.ToolKit.ViewModels.svg)](https://www.nuget.org/packages/TqkLibrary.Asp.ToolKit.ViewModels) | API envelope view models: `ApiResponse<T>`, `ApiErrorResponse` / `ApiError` / `FieldError`, `PagedResult<T>`, `ApiErrorCodes` (no ASP.NET Core dependency). |
| [ViewModels.AspNetCore](src/TqkLibrary.Asp.ToolKit.ViewModels.AspNetCore/README.md) [![NuGet](https://img.shields.io/nuget/v/TqkLibrary.Asp.ToolKit.ViewModels.AspNetCore.svg)](https://www.nuget.org/packages/TqkLibrary.Asp.ToolKit.ViewModels.AspNetCore) | Server side of the API envelope: `AddTqkApiEnvelope` result filter, request id and exception wrapper middlewares, `ApiErrorException`, `VALIDATION_FAILED` field errors. |

Each package has its own README (shown on nuget.org) with install command and usage.

## Releasing

Each package has its own version, set by `<VersionPrefix>` in its csproj. To release a package, bump its `<VersionPrefix>` in the commit that changes it (a breaking change bumps the major of that package only), merge to `master`, then run the **Release** workflow manually on `master` (Actions -> Release -> Run workflow).

The workflow packs every package, pushes to nuget.org only the versions nuget.org does not have yet, and tags each published version as `<Package>/vM.N.P` (for example `Auth.Web/v2.0.0`). Packages whose version did not change are skipped. The new version must be higher than the highest version already on nuget.org. Any build other than the release workflow (`-p:TqkRelease=true`) produces `M.N.P-dev`.

One-time setup on nuget.org (NuGet Trusted Publishing, no API key secret): in the account of `tqk2811`, add a trusted publishing policy with repository owner `tqk2811`, repository `TqkLibrary.Asp.ToolKit`, workflow file `release.yml`, and select the packages of this repository.
