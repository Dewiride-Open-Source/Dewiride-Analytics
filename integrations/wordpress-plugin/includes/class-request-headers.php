<?php
/**
 * What the request WordPress is answering says about itself.
 *
 * @package Dewiride_Analytics
 */

namespace Dewiride\Analytics\WordPress;

if ( ! defined( 'ABSPATH' ) ) {
	exit;
}

/**
 * Reads the request's headers, and what the web server says about the request, cleaning every
 * value as it is read.
 *
 * Whoever sent the request wrote every header in it, so what is read is evidence, not truth. Text
 * is cleaned by `sanitize_text_field()`, which empties a value that is not valid UTF-8, and then of
 * control characters. The path asked for is cleaned as WordPress cleans a web address. Another web
 * address, the query, or a list of addresses a proxy wrote is cleaned by PHP's URL filter, which
 * keeps every character a web address may hold, percent escapes among them, so that an escaped name
 * still reads as it was sent. A value is then cut to a length.
 *
 * WordPress adds slashes to `$_SERVER` once plugins have loaded, and they are taken off as every
 * value is read; a request a security plugin refused before then loses any backslash it held.
 */
final class Request_Headers {

	/**
	 * The most characters kept of a value, unless a shorter limit is asked for.
	 */
	public const LONGEST = 1024;

	/**
	 * A request header holding text, by its name, or an empty string when the request did not
	 * send it.
	 *
	 * @param string $name    The header's name, such as `Sec-Fetch-Dest`.
	 * @param int    $longest The most characters kept.
	 */
	public static function header( string $name, int $longest = self::LONGEST ): string {
		return self::server( self::key( $name ), $longest );
	}

	/**
	 * Text the web server put in `$_SERVER`, or an empty string when there is none.
	 *
	 * @param string $key     The key, such as `REMOTE_ADDR`.
	 * @param int    $longest The most characters kept.
	 */
	public static function server( string $key, int $longest = self::LONGEST ): string {
		if ( ! isset( $_SERVER[ $key ] ) || ! is_string( $_SERVER[ $key ] ) ) {
			return '';
		}

		$value = (string) preg_replace( '/[\x00-\x1F\x7F]+/', '', sanitize_text_field( wp_unslash( $_SERVER[ $key ] ) ) );

		return mb_substr( trim( (string) preg_replace( '/ {2,}/', ' ', $value ) ), 0, $longest );
	}

	/**
	 * A request header holding a web address, such as `Referer`, by its name, or an empty string
	 * when the request did not send it.
	 *
	 * @param string $name    The header's name.
	 * @param int    $longest The most characters kept.
	 */
	public static function web_address( string $name, int $longest ): string {
		return (string) substr( self::url_characters( self::key( $name ) ), 0, $longest );
	}

	/**
	 * The request's query, without its leading `?`, or an empty string when it has none.
	 *
	 * @param int $longest The most characters kept.
	 */
	public static function query( int $longest ): string {
		return (string) substr( self::url_characters( 'QUERY_STRING' ), 0, $longest );
	}

	/**
	 * The end of a request header that lists addresses, or an empty string when the request did
	 * not send it.
	 *
	 * Each proxy appends what it saw to the end of the list it was handed, so the end is the part
	 * that can be believed: cutting a long list from its start, as other headers are cut, would keep
	 * what the visitor wrote and drop what the proxies added. A list longer than the limit loses its
	 * first entries, the cut one among them. A character no address holds is dropped rather than
	 * emptying the list, which would let any visitor empty it; an entry left holding anything else
	 * is simply not an address.
	 *
	 * @param string $name    The header's name, such as `X-Forwarded-For`.
	 * @param int    $longest The most bytes kept, counted from the end.
	 */
	public static function list_end( string $name, int $longest ): string {
		$value = self::url_characters( self::key( $name ) );

		if ( strlen( $value ) > $longest ) {
			$value = (string) substr( $value, -$longest );
			$value = (string) substr( $value, strcspn( $value, ',' ) + 1 );
		}

		return $value;
	}

	/**
	 * The request's method, in capitals, or an empty string when the server named none.
	 */
	public static function method(): string {
		return strtoupper( self::server( 'REQUEST_METHOD', 16 ) );
	}

	/**
	 * The path the request asked for, without its query or fragment, as a web address may hold
	 * it.
	 *
	 * Read as WordPress cleans a web address, which keeps a probe for `/.env` or
	 * `/wp-config.php.bak` exactly as it was sent, and is how the no-script image reads it too.
	 * Every character a path may not hold that is left — bytes that are not ASCII and square
	 * brackets among them — is then written as a percent escape, as is a `%` that does not start
	 * one, so the address is one any reader accepts. A request naming a whole address rather than a
	 * path, as one sent to a proxy does, is read for its path.
	 */
	public static function requested_path(): string {
		$requested = isset( $_SERVER['REQUEST_URI'] ) && is_string( $_SERVER['REQUEST_URI'] )
			? sanitize_url( wp_unslash( $_SERVER['REQUEST_URI'] ) )
			: '';

		if ( 1 === preg_match( '~^[a-z][a-z0-9+.-]*://[^/?#]*~i', $requested, $authority ) ) {
			$requested = substr( $requested, strlen( $authority[0] ) );
		}

		$path = (string) preg_replace_callback(
			'~[^A-Za-z0-9\-._\~!$&\'()*+,;=:@/%]|%(?![0-9A-Fa-f]{2})~',
			static function ( array $character ): string {
				return rawurlencode( $character[0] );
			},
			substr( $requested, 0, strcspn( $requested, '?#' ) )
		);

		return 0 === strpos( $path, '/' ) ? $path : '/' . $path;
	}

	/**
	 * The `$_SERVER` key a request header is kept under.
	 *
	 * @param string $name The header's name.
	 */
	private static function key( string $name ): string {
		return 'HTTP_' . strtoupper( str_replace( '-', '_', $name ) );
	}

	/**
	 * What `$_SERVER` holds under a key, keeping only the characters a web address may hold —
	 * which drops spaces, control characters and bytes that are not ASCII — or an empty string
	 * when it holds no text there.
	 *
	 * @param string $key The key, such as `QUERY_STRING`.
	 */
	private static function url_characters( string $key ): string {
		if ( ! isset( $_SERVER[ $key ] ) || ! is_string( $_SERVER[ $key ] ) ) {
			return '';
		}

		return (string) filter_var( wp_unslash( $_SERVER[ $key ] ), FILTER_SANITIZE_URL );
	}
}
