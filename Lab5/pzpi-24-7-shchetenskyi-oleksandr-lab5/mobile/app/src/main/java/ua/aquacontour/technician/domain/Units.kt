package ua.aquacontour.technician.domain

/** Система мір об'єкта (поле unitSystem у API). */
enum class UnitSystem {
    Metric, Imperial;

    companion object {
        fun parse(text: String?): UnitSystem =
            if (text.equals("Imperial", ignoreCase = true)) Imperial else Metric
    }
}

/** Фізичні величини, які технік вносить вручну; на сервер вони йдуть у метричних одиницях. */
enum class Quantity(val metricUnit: String) {
    Ph(""),
    Temperature("°C"),
    Level("cm"),
    Flow("L/min"),
    Current("A"),
    Custom("");

    fun unit(system: UnitSystem): String = when {
        system == UnitSystem.Metric -> metricUnit
        this == Temperature -> "°F"
        this == Level -> "in"
        this == Flow -> "gal/min"
        else -> metricUnit
    }

    /** Значення в одиницях системи [system] -> метричне значення для сервера. */
    fun toMetric(value: Double, system: UnitSystem): Double {
        if (system == UnitSystem.Metric) return value
        return when (this) {
            Temperature -> (value - 32.0) * 5.0 / 9.0
            Level -> value * CM_PER_INCH
            Flow -> value * LITRES_PER_US_GALLON
            else -> value
        }
    }

    /** Метричне значення з сервера -> значення в одиницях системи [system] для показу. */
    fun fromMetric(value: Double, system: UnitSystem): Double {
        if (system == UnitSystem.Metric) return value
        return when (this) {
            Temperature -> value * 9.0 / 5.0 + 32.0
            Level -> value / CM_PER_INCH
            Flow -> value / LITRES_PER_US_GALLON
            else -> value
        }
    }

    companion object {
        const val CM_PER_INCH = 2.54
        const val LITRES_PER_US_GALLON = 3.785411784
    }
}
