package dev.romcon.data

import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import android.util.Log
import java.security.KeyStore
import java.util.concurrent.ConcurrentHashMap
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/**
 * Encrypts pairing tokens with an AES key that lives in the Android Keystore. The key never leaves the
 * Keystore (on most phones it's held by secure hardware), so a copy of the app's files, even one taken on
 * a rooted phone, doesn't give away the tokens.
 *
 * Each token is bound to its PC's id, so a ciphertext can't be moved to another PC's entry.
 */
internal object TokenCipher {
    private const val TAG = "RomCon"
    private const val KEYSTORE = "AndroidKeyStore"
    private const val ALIAS = "romcon_pairing_tokens"
    private const val TRANSFORMATION = "AES/GCM/NoPadding"
    private const val IV_BYTES = 12
    private const val TAG_BITS = 128

    /** Marks what [encrypt] wrote, so a later format can be told apart. */
    private const val PREFIX = "v1:"

    @Volatile
    private var cached: SecretKey? = null

    // Saved PCs are written back whenever one is used, and read by both the app and the media link service.
    // Remembering what was already encrypted or decrypted in this process spares the Keystore those round trips.
    private val sealedFor = ConcurrentHashMap<Pair<String, String>, String>() // (pc id, token) -> stored
    private val openedFrom = ConcurrentHashMap<Pair<String, String>, String>() // (pc id, stored) -> token

    /** The ciphertext of [token], or null if the Keystore can't be used. */
    fun encrypt(token: String, pcId: String): String? {
        sealedFor[pcId to token]?.let { return it }
        return try {
            val cipher = Cipher.getInstance(TRANSFORMATION)
            cipher.init(Cipher.ENCRYPT_MODE, key(create = true))
            cipher.updateAAD(pcId.toByteArray())
            val iv = cipher.iv
            check(iv.size == IV_BYTES) { "unexpected IV length ${iv.size}" }
            val stored = PREFIX + Base64.encodeToString(iv + cipher.doFinal(token.toByteArray()), Base64.NO_WRAP)
            remember(pcId, token, stored)
            stored
        } catch (e: Exception) {
            Log.w(TAG, "Can't encrypt a pairing token", e)
            null
        }
    }

    /** The token in [stored], or null if it can't be read back (the key is gone or the data was changed). */
    fun decrypt(stored: String, pcId: String): String? {
        openedFrom[pcId to stored]?.let { return it }
        return try {
            require(stored.startsWith(PREFIX)) { "unknown token format" }
            val bytes = Base64.decode(stored.substring(PREFIX.length), Base64.NO_WRAP)
            require(bytes.size > IV_BYTES) { "token data too short" }
            val key = key(create = false) ?: error("the token key is missing")
            val cipher = Cipher.getInstance(TRANSFORMATION)
            cipher.init(Cipher.DECRYPT_MODE, key, GCMParameterSpec(TAG_BITS, bytes, 0, IV_BYTES))
            cipher.updateAAD(pcId.toByteArray())
            val token = String(cipher.doFinal(bytes, IV_BYTES, bytes.size - IV_BYTES))
            remember(pcId, token, stored)
            token
        } catch (e: Exception) {
            Log.w(TAG, "Can't decrypt a pairing token", e)
            null
        }
    }

    private fun remember(pcId: String, token: String, stored: String) {
        sealedFor[pcId to token] = stored
        openedFrom[pcId to stored] = token
    }

    /**
     * The Keystore key, made on first use when [create] is set. Synchronized so that two threads saving at
     * once can't each make a key, the second replacing the one the first just encrypted with.
     */
    @Synchronized
    private fun key(create: Boolean): SecretKey? {
        cached?.let { return it }
        val store = KeyStore.getInstance(KEYSTORE).apply { load(null) }
        val found = store.getKey(ALIAS, null) as SecretKey?
        val key = found ?: if (create) generate() else return null
        cached = key
        return key
    }

    private fun generate(): SecretKey {
        val spec = KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
            .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
            .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
            .setKeySize(256)
            .build()
        return KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, KEYSTORE).run {
            init(spec)
            generateKey()
        }
    }
}
