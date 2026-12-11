package io.github.rel4xi0n.mbb

import android.app.Activity
import android.os.Bundle
import android.widget.TextView

/** Placeholder screen; the setup wizard and status view come in a later plan. */
class MainActivity : Activity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(TextView(this).apply {
            text = "Mouse Beyond Borders"
            textSize = 22f
            setPadding(48, 96, 48, 48)
        })
    }
}
