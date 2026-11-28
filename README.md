# School Admissions Platform

Manage student applications, entrance exams, interviews, and admissions results. The React application uses an ASP.NET Core 8 API and SQL Server.

## Local setup

1. Install .NET 8, a Node.js version supported by Vite 7, and SQL Server.
2. Provision an authorized School Admission database. The scripts under `server/SchoolAdmission/Database` upgrade an existing schema. Run the IQ upgrade first if needed, then the versioned admission settings upgrade. An empty SQL Server database alone is not sufficient.
3. Configure `ConnectionStrings__DefaultConnection` and a private `Jwt__Key` of at least 32 bytes as environment variables for the API. The application expects an existing authorized account to sign in.
4. Start the API: `dotnet run --project server/SchoolAdmission --no-launch-profile --urls http://127.0.0.1:5253`.
5. From the repository root, run `npm ci` and `npm run dev`, then open `http://localhost:5176`.

Use `npm test`, `npm run lint`, and `npm run build` for the front-end checks. See [the deployment guide](DEPLOYMENT_GUIDE.md) for IIS and database upgrade notes.

## License

This project is proprietary and confidential. Unauthorized copying of this file, via any medium, is strictly prohibited.
