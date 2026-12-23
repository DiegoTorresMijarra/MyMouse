pluginManagement {
    repositories {
        google()
        mavenCentral()
        gradlePluginPortal()
    }
}

dependencyResolutionManagement {
    repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
    repositories {
        google()
        mavenCentral()
    }
}

rootProject.name = "MyMouse"
include(":core", ":app")
// Prototipo del dictado (docs/spec-dictado.md §12): app de prueba aparte, se borra cuando el dictado entre en la app.
include(":dictado")
