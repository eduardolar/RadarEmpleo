namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// Las webs que Claude Code deja abrir con WebFetch sin preguntar, en cualquier modo de permisos (también con
/// <c>dontAsk</c>): su <c>checkPermissions</c> mira las reglas deny, ask y allow y, si ninguna encaja, da por buena la
/// petición si el servidor es de esta lista («Preapproved host»). Para que el Rastreo solo abra los sitios de
/// <see cref="DominiosRastreo"/>, cada servidor de aquí va como regla deny (<see cref="DominiosRastreo.ReglasWebFetchDenegadas"/>),
/// que se mira antes.
/// <para>
/// Copiada tal cual de Claude Code 2.1.185 (el <c>new Set([...])</c> de la función de hosts preaprobados de
/// <c>claude.exe</c>, junto a «Preapproved host»). Para actualizarla con otra versión, sin ejecutar <c>claude</c>: buscar
/// en el ejecutable (<c>@anthropic-ai/claude-code/bin/claude.exe</c> de npm o <c>~/.local/share/claude/versions/&lt;versión&gt;</c>)
/// el texto <c>"platform.claude.com","code.claude.com"</c>, copiar la lista entera y cambiar aquí la versión.
/// </para>
/// Las que llevan ruta («github.com/anthropics») Claude las aprueba solo bajo esa ruta, pero la regla deny va por
/// servidor: se bloquea el servidor entero (<see cref="Servidores"/>).
/// </summary>
public static class WebsPreaprobadasClaude
{
    /// <summary>La versión de Claude Code de la que sale <see cref="Lista"/>.</summary>
    public const string Version = "2.1.185";

    /// <summary>La lista tal cual (con sus rutas y su «learn.microsoft.com» repetido).</summary>
    public static readonly IReadOnlyList<string> Lista =
    [
        "platform.claude.com", "code.claude.com", "modelcontextprotocol.io", "github.com/anthropics", "agentskills.io",
        "docs.python.org", "en.cppreference.com", "docs.oracle.com", "learn.microsoft.com", "developer.mozilla.org",
        "go.dev", "pkg.go.dev", "www.php.net", "docs.swift.org", "kotlinlang.org", "ruby-doc.org", "doc.rust-lang.org",
        "www.typescriptlang.org", "react.dev", "angular.io", "vuejs.org", "nextjs.org", "expressjs.com", "nodejs.org",
        "bun.sh", "jquery.com", "getbootstrap.com", "tailwindcss.com", "d3js.org", "threejs.org", "redux.js.org",
        "webpack.js.org", "jestjs.io", "reactrouter.com", "docs.djangoproject.com", "flask.palletsprojects.com",
        "fastapi.tiangolo.com", "pandas.pydata.org", "numpy.org", "www.tensorflow.org", "pytorch.org", "scikit-learn.org",
        "matplotlib.org", "requests.readthedocs.io", "jupyter.org", "laravel.com", "symfony.com",
        "wordpress.org/documentation", "docs.spring.io", "hibernate.org", "tomcat.apache.org", "gradle.org",
        "maven.apache.org", "asp.net", "dotnet.microsoft.com", "blazor.net", "reactnative.dev", "docs.flutter.dev",
        "developer.apple.com", "developer.android.com", "keras.io", "spark.apache.org", "huggingface.co/docs",
        "www.kaggle.com/docs", "www.mongodb.com", "redis.io", "www.postgresql.org", "dev.mysql.com", "www.sqlite.org",
        "graphql.org", "prisma.io", "docs.getdbt.com", "docs.aws.amazon.com", "cloud.google.com", "learn.microsoft.com",
        "kubernetes.io", "www.docker.com", "www.terraform.io", "www.ansible.com", "vercel.com/docs", "docs.stripe.com",
        "docs.netlify.com", "devcenter.heroku.com", "cypress.io", "selenium.dev", "docs.unity.com",
        "docs.unrealengine.com", "git-scm.com", "nginx.org", "httpd.apache.org"
    ];

    /// <summary>Los servidores de <see cref="Lista"/>, sin la ruta y sin repetir, en el mismo orden.</summary>
    public static readonly IReadOnlyList<string> Servidores =
        [.. Lista.Select(w => w.Split('/')[0]).Distinct(StringComparer.OrdinalIgnoreCase)];
}
