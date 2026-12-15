# syntax=docker/dockerfile:1

FROM node:24.21.0-trixie-slim AS assets
WORKDIR /app
COPY go/package.json go/package-lock.json ./
RUN npm ci
COPY go/vite.config.ts go/tsconfig.json ./
COPY go/resources ./resources
COPY go/public ./public
COPY dotnet/Frontend/Welcome.tsx ./resources/js/pages/Welcome.tsx
# Each app shows its own emoji in the shared header: swap Go's gopher for a purple .NET dot.
RUN sed -i 's/🐹/🟣/' resources/js/layouts/AppLayout.tsx && grep -q 🟣 resources/js/layouts/AppLayout.tsx
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:11.0.101 AS server
WORKDIR /src
COPY dotnet/Chirper.csproj dotnet/packages.lock.json ./
RUN dotnet restore --locked-mode
COPY dotnet/ ./
RUN dotnet publish --no-restore -c Release -o /publish

FROM mcr.microsoft.com/dotnet/aspnet:11.0.1
WORKDIR /app
COPY --from=server /publish ./
COPY --from=assets /app/public ./wwwroot
RUN install -d -o app -g app /app/storage
USER app
ENV ASPNETCORE_HTTP_PORTS=8003 \
    Logging__LogLevel__Default=Warning
EXPOSE 8003
ENTRYPOINT ["dotnet", "Chirper.dll"]
