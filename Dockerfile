# La demo publicada de RadarEmpleo (F13): la API en modo Demo sirve la app de Angular desde wwwroot, con datos inventados
# que se vuelven a sembrar al arrancar y cada hora. Tres etapas: node compila la web, el SDK publica la API y la imagen
# final solo lleva el runtime de ASP.NET. Se construye desde la raíz del repo (mira .dockerignore):
#
#   docker build -t radarempleo-demo .
#
# Las imágenes base van por etiqueta y digest (@sha256:…), porque una etiqueta se puede mover. El digest sale de
# «docker buildx imagetools inspect <imagen>» y Dependabot (ecosistema docker) lo mantiene al día.

# --- 1. La web (Angular) ---
FROM node:24-bookworm-slim@sha256:f3690d9da7fcdea20facb2f14f08cbd0f6e442164d8b4bae44f11e850597b48f AS web
WORKDIR /src/web
COPY web/package.json web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/ ./
RUN npx ng build

# --- 2. La API (.NET) ---
FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:aff8e56307cc2389d1b07d60a2d9512402361d445be6e24630e1edf89ae50bcd AS api
WORKDIR /src
# Services incrusta los prompts y el script de PDF; la API lleva la Curriculum inventada de datos-ejemplo.
COPY prompts/ prompts/
COPY scripts/convertir-pdf.ps1 scripts/
COPY datos-ejemplo/ datos-ejemplo/
COPY src/ src/
RUN dotnet publish src/RadarEmpleo.Api/RadarEmpleo.Api.csproj --configuration Release --output /app --nologo
# Las rutas personales nunca van en la imagen (el csproj ya no lo publica y .dockerignore no lo deja entrar).
RUN test ! -e /app/appsettings.Local.json && test -e /app/appsettings.Demo.json

# --- 3. La imagen final ---
FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:446dbac5f41166b69462c29c109999b5bfc893993c4fe112cfe4a25e953272c5
WORKDIR /app
COPY --from=api /app ./
COPY --from=web /src/web/dist/radar-web/browser ./wwwroot
# El disco de la demo (efímero): la BD y su Curriculum, de un usuario sin privilegios.
RUN mkdir /datos && chown "$APP_UID" /datos
# Modo Demo en Production, solo por el endpoint «Publico»: ASPNETCORE_HTTP_PORTS (la imagen trae 8080) y ASPNETCORE_URLS
# vacías, que la demo no arranca con otra escucha. El puerto es el que Render espera (PORT en render.yaml).
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS= \
    ASPNETCORE_URLS= \
    RadarEmpleo__Modo=Demo \
    Kestrel__Endpoints__Publico__Url=http://0.0.0.0:10000
EXPOSE 10000
USER $APP_UID
ENTRYPOINT ["dotnet", "RadarEmpleo.Api.dll"]
