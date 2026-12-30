package cn.harker.remain.data

import android.content.Context
import android.content.SharedPreferences
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

class SecureStore(context: Context) {
    private val prefs: SharedPreferences = context.applicationContext.getSharedPreferences("remain_prefs", Context.MODE_PRIVATE)
    private val alias = "remain_master_key"

    private fun key(): SecretKey? = try {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        val existing = ks.getEntry(alias, null) as? KeyStore.SecretKeyEntry
        if (existing != null) existing.secretKey else {
            val gen = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
            gen.init(
                KeyGenParameterSpec.Builder(alias, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                    .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                    .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                    .setKeySize(256)
                    .build()
            )
            gen.generateKey()
        }
    } catch (_: Exception) {
        null
    }

    private fun encrypt(value: String): String? = try {
        val k = key() ?: return null
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.ENCRYPT_MODE, k)
        val iv = cipher.iv
        val data = cipher.doFinal(value.toByteArray(Charsets.UTF_8))
        Base64.encodeToString(iv, Base64.NO_WRAP) + ":" + Base64.encodeToString(data, Base64.NO_WRAP)
    } catch (_: Exception) {
        null
    }

    private fun decrypt(value: String): String? = try {
        val parts = value.split(":")
        if (parts.size != 2) null else {
            val k = key() ?: return null
            val cipher = Cipher.getInstance("AES/GCM/NoPadding")
            cipher.init(Cipher.DECRYPT_MODE, k, GCMParameterSpec(128, Base64.decode(parts[0], Base64.NO_WRAP)))
            String(cipher.doFinal(Base64.decode(parts[1], Base64.NO_WRAP)), Charsets.UTF_8)
        }
    } catch (_: Exception) {
        null
    }

    var token: String
        get() = prefs.getString("enc_token", null)?.let { decrypt(it) } ?: ""
        set(v) {
            if (v.isBlank()) prefs.edit().remove("enc_token").apply()
            else encrypt(v)?.let { prefs.edit().putString("enc_token", it).apply() }
        }

    var refreshToken: String
        get() = prefs.getString("enc_refresh", null)?.let { decrypt(it) } ?: ""
        set(v) {
            if (v.isBlank()) prefs.edit().remove("enc_refresh").apply()
            else encrypt(v)?.let { prefs.edit().putString("enc_refresh", it).apply() }
        }

    var lastEmail: String
        get() = prefs.getString("last_email", "") ?: ""
        set(v) = prefs.edit().putString("last_email", v).apply()

    var themeMode: String
        get() = prefs.getString("theme_mode", "system") ?: "system"
        set(v) = prefs.edit().putString("theme_mode", v).apply()

    fun clearSession() {
        prefs.edit().remove("enc_token").remove("enc_refresh").apply()
    }
}
