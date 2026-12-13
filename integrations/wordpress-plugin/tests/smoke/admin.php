<?php
/**
 * Opens the screens the plugin adds to, as the administrator would in a browser, inside the
 * WordPress under test.
 *
 * Run by run.sh through WP-CLI:
 *
 *     wp eval-file admin.php
 *
 * The administrator is signed in the way WordPress signs anybody in, with its two cookies, and
 * each screen is fetched from the web server, so that WordPress renders it answering a browser,
 * with WP_DEBUG on, rather than inside WP-CLI. Each must answer 200 and show what the plugin puts
 * there: the settings page its form, the Plugins screen the link to it, and the privacy policy
 * guide the plugin's suggested text. Prints `ok` when every screen did, and otherwise one line for
 * each that did not.
 *
 * @package Dewiride_Analytics
 */

namespace Dewiride\Analytics\WordPress\Tests\Smoke;

use Dewiride\Analytics\WordPress\Privacy_Policy;
use Dewiride\Analytics\WordPress\Settings;
use Dewiride\Analytics\WordPress\Settings_Page;
use WP_HTML_Tag_Processor;

/**
 * The name of one of WordPress's sign-in cookies, which WordPress defines as it starts.
 *
 * @param string $constant The constant naming it, such as `AUTH_COOKIE`.
 */
function cookie_name( string $constant ): string {
	$name = constant( $constant );

	return is_string( $name ) ? $name : '';
}

/**
 * The cookies a browser signed in as the administrator sends.
 */
function signed_in(): string {
	$expires = time() + HOUR_IN_SECONDS;

	return cookie_name( 'AUTH_COOKIE' ) . '=' . rawurlencode( wp_generate_auth_cookie( 1, $expires, 'auth' ) )
		. '; ' . cookie_name( 'LOGGED_IN_COOKIE' ) . '=' . rawurlencode( wp_generate_auth_cookie( 1, $expires, 'logged_in' ) );
}

/**
 * Whether a page holds a tag whose attribute holds the given text.
 *
 * @param string $html      The page.
 * @param string $tag_name  The tag's name.
 * @param string $attribute The attribute's name.
 * @param string $text      What the attribute's value must hold.
 * @phpstan-param non-empty-string $tag_name
 */
function holds( string $html, string $tag_name, string $attribute, string $text ): bool {
	$processor = new WP_HTML_Tag_Processor( $html );

	while ( $processor->next_tag( array( 'tag_name' => $tag_name ) ) ) {
		$value = $processor->get_attribute( $attribute );

		if ( is_string( $value ) && false !== strpos( $value, $text ) ) {
			return true;
		}
	}

	return false;
}

/**
 * The first paragraph of the plugin's suggested privacy policy text, as the guide prints it.
 */
function first_paragraph(): string {
	$text = Privacy_Policy::text();
	$open = strpos( $text, '<p>' ) + strlen( '<p>' );

	return substr( $text, $open, (int) strpos( $text, '</p>' ) - $open );
}

/**
 * Each screen by what it is called, with its address inside the dashboard and what it must show.
 *
 * @return array<string, array{string, callable(string): bool}>
 */
function screens(): array {
	return array(
		'the settings page'        => array(
			'options-general.php?page=' . Settings_Page::SLUG,
			static function ( string $html ): bool {
				return holds( $html, 'input', 'name', Settings::OPTION . '[address]' ) && holds( $html, 'input', 'value', Settings::GROUP );
			},
		),
		'the Plugins screen'       => array(
			'plugins.php',
			static function ( string $html ): bool {
				return holds( $html, 'a', 'href', 'options-general.php?page=' . Settings_Page::SLUG );
			},
		),
		'the privacy policy guide' => array(
			'options-privacy.php?tab=policyguide',
			static function ( string $html ): bool {
				return false !== strpos( $html, first_paragraph() );
			},
		),
	);
}

/**
 * Opens every screen and prints what failed, or `ok`.
 */
function main(): void {
	$cookie   = signed_in();
	$failures = array();

	foreach ( screens() as $screen => list( $path, $shows ) ) {
		$response = wp_remote_get(
			admin_url( $path ),
			array(
				'headers'     => array( 'Cookie' => $cookie ),
				'redirection' => 0,
				'timeout'     => 30,
			)
		);

		if ( is_wp_error( $response ) ) {
			$failures[] = $screen . ' could not be fetched: ' . $response->get_error_message();
		} elseif ( 200 !== wp_remote_retrieve_response_code( $response ) ) {
			$failures[] = $screen . ' answered ' . wp_remote_retrieve_response_code( $response );
		} elseif ( ! $shows( wp_remote_retrieve_body( $response ) ) ) {
			$failures[] = $screen . ' did not show what the plugin puts there';
		}
	}

	// phpcs:ignore WordPress.Security.EscapeOutput.OutputNotEscaped -- Plain text for the terminal running the harness.
	echo array() === $failures ? "ok\n" : implode( "\n", $failures ) . "\n";
}

main();
