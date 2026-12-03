# SystemCorteReconex Backend API

API REST (.NET 8) + SignalR + SOAP `wsBS` + Itinero para gestión de Cortes y Reconexiones.

## Variables de entorno requeridas en Render (`Environment`)
- `ConnectionStrings__DefaultConnection`: cadena de conexión SQL Server (`Server=...;Database=...;User Id=...;Password=...;TrustServerCertificate=True;`)
- `Jwt__SigningKey`: clave secreta >= 32 caracteres
- `SoapInstitutional__EndpointUrl`: URL del servicio SOAP institucional (`http://181.115.147.222/wsqrtest/wsbs.asmx`)
- `ITINERO_ROUTERDB_URL` *(opcional)*: URL pública HTTPS para descargar `bolivia.routerdb` al iniciar el contenedor

## Endpoint de salud (Render Health Check)
- `GET /health`
