# frozen_string_literal: true

module ProjektniBiro
  module SiteDesignPro
    # Traffic signs: an element of type road.traffic_sign carries the chosen sign in the parameter signCode, and
    # the sign's own 3D model (from the user's SketchUp sign set) is the component
    # Assets/Traffic/road.traffic_sign/znakovi/<signCode>.skp, with the insertion point at the foot of the post and
    # the face readable from local -Y (as the sign_post builder). The list of signs is shared/catalog/traffic-signs.json.
    module TrafficSigns
      TYPE_ID = 'road.traffic_sign'
      PARAM = 'signCode'
      NONE = 'none'

      def self.dir
        File.expand_path('../Assets/Traffic/road.traffic_sign/znakovi', __dir__)
      end

      # The sign model for an element, or nil (another type, no sign chosen, or a sign this version does not have).
      def self.model_path(element)
        return nil unless element.type_id == TYPE_ID && element.kind == 'point'

        id = element.text(PARAM, NONE).to_s
        return nil if id.empty? || id == NONE || id !~ /\A[a-z0-9-]+\z/

        path = File.join(dir, "#{id}.skp")
        File.file?(path) ? path : nil
      end
    end
  end
end
