# Auto Catalog domain

## Vehicle specifications

| Term | Meaning |
| --- | --- |
| [Brand](../../../src/Services/AutoCatalog/AutoCatalog.Domain/Specs/Brand.cs) | A manufacturer with a name, country, and production years. |
| [Model](../../../src/Services/AutoCatalog/AutoCatalog.Domain/Specs/Model.cs) | A vehicle line that belongs to one brand. |
| [Generation](../../../src/Services/AutoCatalog/AutoCatalog.Domain/Specs/Generation.cs) | A version of a model with its own production years and engines. |
| [Engine](../../../src/Services/AutoCatalog/AutoCatalog.Domain/Specs/Engine.cs) | An engine for one generation with a fuel type, volume, horsepower, and torque. |
| [Car configuration](../../../src/Services/AutoCatalog/AutoCatalog.Domain/Transport/Cars/Сar.cs) | A reusable combination of brand, model, generation, engine, transmission, drive type, and body type. A configuration has its own GUID, measurements, and optional photo. |

## Rules that affect changes

- A brand or generation is active when `YearTo` is unset. The [brand list query](../../../src/Services/AutoCatalog/AutoCatalog.Application/Brands/GetBrands/GetBrandsHandler.cs) and [car detail query](../../../src/Services/AutoCatalog/AutoCatalog.Application/Cars/GetCarById/GetCarByIdHandler.cs) use the current UTC year when presenting an open-ended production period in their responses.
- A car configuration requires existing specification records and positive consumption, acceleration, fuel tank capacity, and dimensions. EF Core defines an alternate key over the seven specification IDs, so one combination identifies one configuration. [Create handler](../../../src/Services/AutoCatalog/AutoCatalog.Application/Cars/CreateCar/CreateCarHandler.cs) · [Validation rules](../../../src/Services/AutoCatalog/AutoCatalog.Application/Cars/CreateCar/CreateCarCommandValidator.cs) · [Configuration mapping](../../../src/Services/AutoCatalog/AutoCatalog.Infrastructure/Configurations/CarConfiguration.cs)
- Brand, model, generation, and engine relationships use cascading deletes for dependent configurations. Check the affected relationships when changing catalog deletion. [EF Core mappings](../../../src/Services/AutoCatalog/AutoCatalog.Infrastructure/Configurations)
- Auto Catalog supplies shared specifications. Ad Service stores a vehicle snapshot on each advertisement together with seller-entered details such as year and mileage. [Ad Service domain rules](../ad-service/DOMAIN.md#advertisement-and-snapshots)
