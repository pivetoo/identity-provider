FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
ARG PROJECT
WORKDIR /source
COPY . .
RUN dotnet publish "src/$PROJECT" -c Release -o /app -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine
ARG PROJECT
ENV APP_DLL="$PROJECT.dll"
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
# exec replaces the shell, so that the process receives the stop signal.
ENTRYPOINT ["sh", "-c", "exec dotnet \"$APP_DLL\" \"$@\"", "--"]
